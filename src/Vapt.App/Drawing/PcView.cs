using System.Numerics;
using Microsoft.UI.Composition;
using Microsoft.UI.Dispatching;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Automation;
using Microsoft.UI.Xaml.Automation.Peers;
using Microsoft.UI.Xaml.Controls;
using Microsoft.UI.Xaml.Hosting;
using Microsoft.UI.Xaml.Input;
using Microsoft.UI.Xaml.Markup;
using Microsoft.UI.Xaml.Media;
using Microsoft.UI.Xaml.Media.Animation;
using Microsoft.UI.Xaml.Shapes;
using Vapt.Core.Drawing;
using Vapt.Core.Home;
using Windows.Foundation;

namespace Vapt.Drawing;

/// <summary>
/// O PC desenhado: peças em traço, setas e rótulos por cima, cartão ao passar o mouse e aproximação
/// ao clicar. O texto nunca faz parte do desenho: fica em botões de tamanho fixo.
/// </summary>
public sealed partial class PcView : Grid
{
    private const double LabelWidth = 148;

    private readonly Canvas _paper = new();
    private readonly Canvas _world = new();
    private readonly CompositeTransform _camera = new();
    private readonly Canvas _leaders = new() { IsHitTestVisible = false };
    private readonly Canvas _labels = new();
    private readonly Canvas _over = new();
    private readonly ScrollViewer _list = new() { Visibility = Visibility.Collapsed, Padding = new Thickness(0, 4, 0, 0) };
    private readonly Border _card;
    private readonly StackPanel _cardBody = new() { Spacing = 2 };
    private readonly TextBlock _waiting;
    private readonly DispatcherQueueTimer _hover;
    private readonly DispatcherQueueTimer _leave;
    private readonly Dictionary<string, Canvas> _parts = [];
    private readonly Dictionary<string, LabelView> _labelViews = [];
    private readonly List<(Microsoft.UI.Xaml.Shapes.Path Path, double Px)> _strokes = [];
    private readonly List<(string Part, Microsoft.UI.Xaml.Shapes.Path Blades, FanShape Fan)> _fans = [];
    private Microsoft.UI.Xaml.Shapes.Path? _outline;
    private Scene? _scene;
    private double _scale = 1;
    private string? _hot;
    private string? _pending;
    private string? _zoomed;
    private bool _listMode;
    private bool _entering;
    private Storyboard? _zoomStory;
    private DateTime _cardHiddenAt;

    public PcView()
    {
        Background = new SolidColorBrush(Microsoft.UI.Colors.Transparent);
        _world.RenderTransform = _camera;
        AutomationProperties.SetAccessibilityView(_paper, AccessibilityView.Raw);
        AutomationProperties.SetAccessibilityView(_world, AccessibilityView.Raw);
        AutomationProperties.SetAccessibilityView(_leaders, AccessibilityView.Raw);
        _card = new Border
        {
            Width = 260,
            Padding = new Thickness(14, 12, 14, 12),
            CornerRadius = new CornerRadius(10),
            BorderThickness = new Thickness(1),
            Background = Brush("SolidBackgroundFillColorSecondaryBrush"),
            BorderBrush = Brush("ControlStrongStrokeColorDefaultBrush"),
            Visibility = Visibility.Collapsed,
            Child = _cardBody,
        };
        _waiting = new TextBlock
        {
            Text = "Lendo as peças do seu PC…",
            HorizontalAlignment = HorizontalAlignment.Center,
            VerticalAlignment = VerticalAlignment.Bottom,
            Margin = new Thickness(0, 0, 0, 12),
            Foreground = Brush("TextFillColorSecondaryBrush"),
            Visibility = Visibility.Collapsed,
        };
        _over.Children.Add(_card);
        foreach (var layer in new UIElement[] { _paper, _world, _leaders, _labels, _over, _waiting, _list })
        {
            Children.Add(layer);
        }

        _hover = DispatcherQueue.CreateTimer();
        _hover.IsRepeating = false;
        _hover.Interval = TimeSpan.FromMilliseconds(160);
        _hover.Tick += (_, _) => ShowCard(_pending);
        _leave = DispatcherQueue.CreateTimer();
        _leave.IsRepeating = false;
        _leave.Interval = TimeSpan.FromMilliseconds(120);
        _leave.Tick += (_, _) => SetHot(null);
        _card.PointerEntered += (_, _) => _leave.Stop();
        _card.PointerExited += (_, _) => _leave.Start();
        Tapped += (_, _) =>
        {
            if (_zoomed is not null)
            {
                OutsideTapped?.Invoke();
            }
        };
        SizeChanged += (_, _) => Refit();
        Unloaded += (_, _) =>
        {
            _hover.Stop();
            _leave.Stop();
            StopFans();
        };
    }

    /// <summary>A pessoa escolheu a peça (verdadeiro = pelo teclado).</summary>
    public event Action<string, bool>? PartInvoked;

    /// <summary>Com uma peça aproximada, a pessoa clicou fora dela.</summary>
    public event Action? OutsideTapped;

    /// <summary>Linhas do cartão da peça.</summary>
    public Func<string, IReadOnlyList<SheetRow>>? CardRows { get; set; }

    /// <summary>Texto atual do rótulo da peça.</summary>
    public Func<string, PartLabel>? LabelOf { get; set; }

    public bool Animations { get; set; } = true;

    public string? Zoomed => _zoomed;

    private static Brush Brush(string key) => (Brush)Application.Current.Resources[key];

    private static bool HighContrast => new Windows.UI.ViewManagement.AccessibilitySettings().HighContrast;

    /// <summary>Troca o desenho. Os rótulos seguem a ordem dada (é a ordem do Tab).</summary>
    public void Show(Scene scene, IReadOnlyList<string> order, bool waiting)
    {
        // Começa sempre do estado normal: os botões antigos podem estar na lista, e o zoom escondia os rótulos.
        SetListMode(false);
        _labels.Visibility = _leaders.Visibility = Visibility.Visible;
        _list.IsEnabled = true;
        _zoomStory?.Stop();
        _zoomStory = null;
        _entering = false;
        _scene = scene;
        _hot = _pending = _zoomed = null;
        _card.Visibility = Visibility.Collapsed;
        _world.Children.Clear();
        _parts.Clear();
        _strokes.Clear();
        _fans.Clear();
        _labels.Children.Clear();
        _labelViews.Clear();
        _outline = null;
        _waiting.Visibility = waiting ? Visibility.Visible : Visibility.Collapsed;
        _world.Opacity = waiting ? 0.4 : 1;

        var board = new Canvas();
        AddShapes(board, scene.Board);
        _outline = board.Children.OfType<Microsoft.UI.Xaml.Shapes.Path>().FirstOrDefault();
        _world.Children.Add(board);
        var cables = new Canvas();
        AddShapes(cables, scene.Cables);
        _world.Children.Add(cables);
        foreach (var part in scene.Parts)
        {
            var canvas = new Canvas();
            AddShapes(canvas, part.Shapes);
            foreach (var fan in part.Fans)
            {
                var blades = NewPath(fan.BladesData, Ink.Secondary, false);
                canvas.Children.Add(blades);
                _fans.Add((part.Id, blades, fan));
            }

            var id = part.Id;
            var hit = new Rectangle { Width = part.Box.W + 8, Height = part.Box.H + 8, Fill = new SolidColorBrush(Microsoft.UI.Colors.Transparent) };
            Canvas.SetLeft(hit, part.Box.X - 4);
            Canvas.SetTop(hit, part.Box.Y - 4);
            hit.PointerEntered += (_, _) => Enter(id, instant: false);
            hit.PointerExited += (_, _) => _leave.Start();
            hit.Tapped += (_, e) =>
            {
                // Aproximado, o clique fora da peça (mesmo em cima de outra) volta ao PC inteiro.
                if (_zoomed is null)
                {
                    e.Handled = true;
                    PartInvoked?.Invoke(id, false);
                }
                else if (_zoomed == id)
                {
                    e.Handled = true;
                }
            };
            canvas.Children.Add(hit);
            _world.Children.Add(canvas);
            _parts[id] = canvas;
        }

        if (!waiting)
        {
            foreach (var id in order.Where(_parts.ContainsKey))
            {
                var view = new LabelView(LabelWidth);
                // O toque chega depois do Click: sem isto, abrir pelo rótulo contaria como "clicou fora" e fecharia na hora.
                view.Tapped += (_, e) => e.Handled = true;
                view.PointerEntered += (_, _) => Enter(id, instant: false);
                view.PointerExited += (_, _) => _leave.Start();
                view.GotFocus += (s, _) =>
                {
                    if (((Control)s).FocusState == FocusState.Keyboard)
                    {
                        Enter(id, instant: false);
                    }
                };
                view.LostFocus += (_, _) => _leave.Start();
                view.Click += (s, _) => PartInvoked?.Invoke(id, ((Control)s).FocusState != FocusState.Pointer);
                _labels.Children.Add(view);
                _labelViews[id] = view;
            }
        }

        UpdateTexts();
        Refit();
    }

    /// <summary>Atualiza só os textos: nenhum botão é recriado, então o foco não se perde.</summary>
    public void UpdateTexts()
    {
        if (LabelOf is null)
        {
            return;
        }

        var resized = false;
        foreach (var (id, view) in _labelViews)
        {
            resized |= view.Set(LabelOf(id));
        }

        if (resized)
        {
            DispatcherQueue.TryEnqueue(PlaceLabels);
        }

        if (_card.Visibility == Visibility.Visible && _hot is { } hot)
        {
            FillCard(hot);
        }
    }

    public void FocusLabel(string id, bool keyboard)
    {
        if (_labelViews.TryGetValue(id, out var view))
        {
            view.Focus(keyboard ? FocusState.Keyboard : FocusState.Programmatic);
        }
    }

    /// <summary>Aproxima de uma peça, ou volta ao PC inteiro com nulo.</summary>
    public void Zoom(string? id, bool animate)
    {
        if (_scene is null || (id is not null && !_parts.ContainsKey(id)))
        {
            return;
        }

        FinishEntrance();
        SetHot(null);
        _zoomed = id;
        _card.Visibility = Visibility.Collapsed;
        _leaders.Visibility = _labels.Visibility = id is null && !_listMode ? Visibility.Visible : Visibility.Collapsed;
        _list.IsEnabled = id is null;
        var (scale, x, y) = Camera();
        Dim(id);
        SpinFans();
        if (!animate || !Animations || ActualWidth <= 0)
        {
            SetCamera(scale, x, y);
            return;
        }

        var ease = new CubicEase { EasingMode = EasingMode.EaseInOut };
        _zoomStory?.Stop();
        var story = new Storyboard();
        foreach (var (property, to) in new[] { ("ScaleX", scale), ("ScaleY", scale), ("TranslateX", x), ("TranslateY", y) })
        {
            var a = new DoubleAnimation { To = to, Duration = TimeSpan.FromMilliseconds(340), EasingFunction = ease };
            Storyboard.SetTarget(a, _camera);
            Storyboard.SetTargetProperty(a, property);
            story.Children.Add(a);
        }

        story.Completed += (_, _) =>
        {
            story.Stop();
            if (_zoomStory == story)
            {
                _zoomStory = null;
            }

            if (_zoomed == id && _zoomStory is null)
            {
                var (s, tx, ty) = Camera();
                SetCamera(s, tx, ty);
            }
        };
        _zoomStory = story;
        story.Begin();
    }

    // ── Desenho ──────────────────────────────────────────────────────────

    private void AddShapes(Canvas canvas, IReadOnlyList<Core.Drawing.Shape> shapes)
    {
        foreach (var s in shapes)
        {
            canvas.Children.Add(NewPath(s.PathData, s.Ink, s.Filled));
        }
    }

    private Microsoft.UI.Xaml.Shapes.Path NewPath(string data, Ink ink, bool filled)
    {
        var path = new Microsoft.UI.Xaml.Shapes.Path
        {
            Data = (Geometry)XamlBindingHelper.ConvertValue(typeof(Geometry), data),
            Stroke = ink switch
            {
                Ink.Main => Brush("TextFillColorPrimaryBrush"),
                Ink.Secondary or Ink.Assembly => Brush("ControlStrongStrokeColorDefaultBrush"),
                Ink.Divider => Brush(HighContrast ? "TextFillColorPrimaryBrush" : "ControlStrokeColorDefaultBrush"),
                Ink.Gold => HighContrast ? Brush("ControlStrongStrokeColorDefaultBrush") : Brush("VaptGoldBrush"),
                _ => Brush("AccentTextFillColorPrimaryBrush"),
            },
            Fill = !filled ? null : ink == Ink.Igpu ? new SolidColorBrush(((SolidColorBrush)Brush("AccentTextFillColorPrimaryBrush")).Color) { Opacity = 0.16 } : Brush("ApplicationPageBackgroundThemeBrush"),
            StrokeLineJoin = PenLineJoin.Round,
            IsHitTestVisible = false,
        };
        if (ink == Ink.Main)
        {
            path.Opacity = 0.88;
        }

        if (ink == Ink.Assembly)
        {
            path.StrokeDashArray = [3, 5];
        }

        _strokes.Add((path, ink is Ink.Main or Ink.Igpu ? 1.1 : 0.9));
        return path;
    }

    /// <summary>Enquadramento: o PC inteiro com folga para os rótulos, ou a peça aproximada.</summary>
    private (double Scale, double X, double Y) Camera()
    {
        var b = _scene!.Bounds;
        if (_zoomed is { } id && _scene.Parts.FirstOrDefault(p => p.Id == id) is { } part)
        {
            var k = Math.Min(2.6, Math.Min((ActualWidth - 80) / (part.Box.W + 40), (ActualHeight - 80) / (part.Box.H + 40)));
            return (k, (ActualWidth / 2) - ((part.Box.X + (part.Box.W / 2)) * k), (ActualHeight / 2) - ((part.Box.Y + (part.Box.H / 2)) * k));
        }

        double M(LabelSide side, double none) => _labelViews.Count > 0 && _scene.Parts.Any(p => p.Side == side) ? LabelWidth + 30 : none;
        double left = M(LabelSide.Left, 20), right = M(LabelSide.Right, 20);
        double top = _labelViews.Count > 0 && _scene.Parts.Any(p => p.Side == LabelSide.Top) ? Math.Min(112, ActualHeight * 0.22) : 16;
        var scale = Math.Clamp(Math.Min((ActualWidth - left - right) / b.W, (ActualHeight - top - 16) / b.H), 0.05, 1.25);
        var x = left + ((ActualWidth - left - right - (b.W * scale)) / 2) - (b.X * scale);
        var y = top + ((ActualHeight - top - 16 - (b.H * scale)) / 2) - (b.Y * scale);
        return (scale, x, y);
    }

    private void SetCamera(double scale, double x, double y)
    {
        _scale = scale;
        _camera.ScaleX = _camera.ScaleY = scale;
        _camera.TranslateX = x;
        _camera.TranslateY = y;
        // O traço tem sempre a mesma espessura na tela.
        foreach (var (path, px) in _strokes)
        {
            path.StrokeThickness = px / scale;
        }

        PlaceLabels();
    }

    private void Refit()
    {
        if (_scene is null || ActualWidth < 40 || ActualHeight < 40)
        {
            return;
        }

        Clip = new RectangleGeometry { Rect = new Rect(0, 0, ActualWidth, ActualHeight) };
        DrawPaper();
        var (scale, x, y) = Camera();
        SetCamera(scale, x, y);
    }

    /// <summary>Papel quadriculado de 24 px, quase invisível.</summary>
    private void DrawPaper()
    {
        _paper.Children.Clear();
        if (HighContrast)
        {
            return;
        }

        var data = new System.Text.StringBuilder();
        for (double x = 24; x < ActualWidth; x += 24)
        {
            data.Append($"M{Pen.N(x)},0 L{Pen.N(x)},{Pen.N(ActualHeight)} ");
        }

        for (double y = 24; y < ActualHeight; y += 24)
        {
            data.Append($"M0,{Pen.N(y)} L{Pen.N(ActualWidth)},{Pen.N(y)} ");
        }

        if (data.Length > 0)
        {
            _paper.Children.Add(new Microsoft.UI.Xaml.Shapes.Path
            {
                Data = (Geometry)XamlBindingHelper.ConvertValue(typeof(Geometry), data.ToString()),
                Stroke = Brush("TextFillColorPrimaryBrush"),
                StrokeThickness = 1,
                Opacity = 0.035,
            });
        }
    }

    private Point ToView(PointD p) => new((p.X * _scale) + _camera.TranslateX, (p.Y * _scale) + _camera.TranslateY);

    private void PlaceLabels()
    {
        // No meio da aproximação as âncoras ainda estão andando; o fim dela reposiciona tudo.
        if (_scene is null || _zoomed is not null || _zoomStory is not null || ActualWidth < 40)
        {
            return;
        }

        IReadOnlyList<LabelBox>? boxes = null;
        foreach (var compact in new[] { false, true })
        {
            var requests = new List<LabelRequest>();
            foreach (var part in _scene.Parts)
            {
                if (_labelViews.TryGetValue(part.Id, out var view))
                {
                    view.Compact = compact;
                    view.Measure(new Size(LabelWidth, 400));
                    var a = ToView(part.Anchor);
                    requests.Add(new LabelRequest(part.Id, new PointD(a.X, a.Y), part.Side, new SizeD(Math.Ceiling(view.DesiredSize.Width), Math.Ceiling(view.DesiredSize.Height))));
                }
            }

            var o = ToView(new PointD(_scene.Bounds.X, _scene.Bounds.Y));
            boxes = LabelLayout.Place(requests, new SizeD(ActualWidth, ActualHeight), new RectD(o.X, o.Y, _scene.Bounds.W * _scale, _scene.Bounds.H * _scale), 14);
            if (boxes is not null)
            {
                break;
            }
        }

        // Pequeno demais para ler o desenho: vira a lista das peças, com os mesmos textos.
        var list = _labelViews.Count > 0 && (boxes is null || _scale < 0.3);
        SetListMode(list);
        _leaders.Children.Clear();
        if (list || boxes is null)
        {
            foreach (var view in _labelViews.Values)
            {
                view.Compact = false;
            }

            return;
        }

        foreach (var box in boxes)
        {
            var view = _labelViews[box.PartId];
            Canvas.SetLeft(view, box.Rect.X);
            Canvas.SetTop(view, box.Rect.Y);
            view.Width = box.Rect.W;
            var a = ToView(_scene.Parts.First(p => p.Id == box.PartId).Anchor);
            var brush = Brush(view.Warns ? "SystemFillColorCautionBrush" : "AccentTextFillColorPrimaryBrush");
            var line = new Line { X1 = a.X, Y1 = a.Y, X2 = box.LeaderEnd.X, Y2 = box.LeaderEnd.Y, Stroke = brush, StrokeThickness = 1, Opacity = 0.8, Tag = box.PartId };
            if (view.Warns)
            {
                line.StrokeDashArray = [4, 3];
            }

            var dot = new Ellipse { Width = 5.2, Height = 5.2, Fill = brush, Tag = box.PartId };
            Canvas.SetLeft(dot, a.X - 2.6);
            Canvas.SetTop(dot, a.Y - 2.6);
            _leaders.Children.Add(line);
            _leaders.Children.Add(dot);
        }

        if (_hot is not null)
        {
            Dim(_hot);
        }
    }

    private void SetListMode(bool on)
    {
        if (on == _listMode)
        {
            return;
        }

        _listMode = on;
        _world.Visibility = on ? Visibility.Collapsed : Visibility.Visible;
        _labels.Visibility = _leaders.Visibility = on ? Visibility.Collapsed : Visibility.Visible;
        _list.Visibility = on ? Visibility.Visible : Visibility.Collapsed;
        // Os mesmos botões mudam de casa: continuam com foco, textos e clique.
        if (on)
        {
            var panel = new StackPanel { Spacing = 6, Margin = new Thickness(8, 0, 12, 8) };
            foreach (var view in _labelViews.Values)
            {
                _labels.Children.Remove(view);
                view.Wide = true;
                panel.Children.Add(view);
            }

            _list.Content = panel;
        }
        else
        {
            (_list.Content as Panel)?.Children.Clear();
            _list.Content = null;
            foreach (var view in _labelViews.Values)
            {
                view.Wide = false;
                _labels.Children.Add(view);
            }
        }
    }

    // ── Mouse e foco ─────────────────────────────────────────────────────

    private void Enter(string id, bool instant)
    {
        _leave.Stop();
        FinishEntrance();
        if (_zoomed is not null)
        {
            return;
        }

        var wasOpen = _card.Visibility == Visibility.Visible || DateTime.UtcNow - _cardHiddenAt < TimeSpan.FromMilliseconds(400);
        SetHot(id);
        _pending = id;
        if (instant || wasOpen)
        {
            ShowCard(id);
        }
        else
        {
            _hover.Start();
        }
    }

    private void SetHot(string? id)
    {
        if (_hot == id)
        {
            return;
        }

        _hot = id;
        _hover.Stop();
        if (id is null && _card.Visibility == Visibility.Visible)
        {
            _card.Visibility = Visibility.Collapsed;
            _cardHiddenAt = DateTime.UtcNow;
        }

        Dim(id);
        SpinFans();
    }

    /// <summary>Com uma peça em foco, os traços das outras escurecem. O texto dos rótulos, não.</summary>
    private void Dim(string? id)
    {
        foreach (var (part, canvas) in _parts)
        {
            SetOpacity(canvas, id is null || part == id ? 1 : 0.3f);
        }

        foreach (var child in _leaders.Children.OfType<FrameworkElement>())
        {
            child.Opacity = id is null || (string?)child.Tag == id ? 0.8 : 0.25;
        }

        foreach (var (part, view) in _labelViews)
        {
            view.Hot = part == id;
        }
    }

    /// <summary>
    /// A opacidade das peças é sempre a do Visual: misturar com a do elemento (ou com OpacityTransition)
    /// faz a Composition recusar a animação e derruba o app.
    /// </summary>
    private void SetOpacity(UIElement e, float value)
    {
        var visual = ElementCompositionPreview.GetElementVisual(e);
        if (!Animations)
        {
            visual.StopAnimation("Opacity");
            visual.Opacity = value;
            return;
        }

        var a = visual.Compositor.CreateScalarKeyFrameAnimation();
        a.InsertKeyFrame(1, value);
        a.Duration = TimeSpan.FromMilliseconds(180);
        visual.StartAnimation("Opacity", a);
    }

    private void ShowCard(string? id)
    {
        if (id is null || id != _hot || _listMode || _scene?.Parts.FirstOrDefault(p => p.Id == id) is not { } part)
        {
            return;
        }

        FillCard(id);
        _card.Measure(new Size(260, 600));
        var box = new Rect(ToView(new PointD(part.Box.X, part.Box.Y)), ToView(new PointD(part.Box.Right, part.Box.Bottom)));
        double w = 260, h = _card.DesiredSize.Height;
        // Do lado oposto ao rótulo, sem cobrir a peça se der.
        var x = part.Side == LabelSide.Right ? box.Left - w - 14 : box.Right + 14;
        x = Math.Clamp(x, 8, Math.Max(8, ActualWidth - w - 8));
        var y = Math.Clamp(box.Top + (box.Height / 2) - (h / 2), 8, Math.Max(8, ActualHeight - h - 8));
        Canvas.SetLeft(_card, x);
        Canvas.SetTop(_card, y);
        _card.Visibility = Visibility.Visible;
        if (Animations)
        {
            var visual = ElementCompositionPreview.GetElementVisual(_card);
            var fade = visual.Compositor.CreateScalarKeyFrameAnimation();
            fade.InsertKeyFrame(0, 0);
            fade.InsertKeyFrame(1, 1);
            fade.Duration = TimeSpan.FromMilliseconds(120);
            visual.StartAnimation("Opacity", fade);
        }
    }

    private void FillCard(string id)
    {
        _cardBody.Children.Clear();
        _cardBody.Children.Add(new TextBlock { Text = LabelOf?.Invoke(id).Name ?? "", Style = (Style)Application.Current.Resources["BodyStrongTextBlockStyle"], Margin = new Thickness(0, 0, 0, 4) });
        foreach (var row in CardRows?.Invoke(id) ?? [])
        {
            _cardBody.Children.Add(SheetRows.Build(row, compact: true));
        }

        _cardBody.Children.Add(new TextBlock
        {
            Text = "Enter ou clique abre a ficha",
            Style = (Style)Application.Current.Resources["CaptionTextBlockStyle"],
            Foreground = Brush("AccentTextFillColorPrimaryBrush"),
            Margin = new Thickness(0, 6, 0, 0),
        });
    }

    /// <summary>"Vapt vupt": a peça acende e ganha um "Resolvido" por um instante.</summary>
    public void Pulse(string id)
    {
        if (_scene?.Parts.FirstOrDefault(p => p.Id == id) is not { } part || _listMode || _zoomed is not null)
        {
            return;
        }

        var tag = new Border
        {
            Padding = new Thickness(10, 4, 10, 5),
            CornerRadius = new CornerRadius(10),
            Background = Brush("SystemFillColorSuccessBrush"),
            IsHitTestVisible = false,
            Child = new TextBlock { Text = "Resolvido", FontSize = 13, FontWeight = Microsoft.UI.Text.FontWeights.SemiBold, Foreground = Brush("ApplicationPageBackgroundThemeBrush") },
        };
        var at = ToView(new PointD(part.Box.X + (part.Box.W / 2), part.Box.Y + (part.Box.H / 2)));
        Canvas.SetLeft(tag, at.X - 42);
        Canvas.SetTop(tag, at.Y - 14);
        _over.Children.Add(tag);
        var timer = DispatcherQueue.CreateTimer();
        timer.IsRepeating = false;
        timer.Interval = TimeSpan.FromMilliseconds(1600);
        timer.Tick += (_, _) => _over.Children.Remove(tag);
        timer.Start();
        if (!Animations)
        {
            return;
        }

        var visual = ElementCompositionPreview.GetElementVisual(_parts[id]);
        var flash = visual.Compositor.CreateScalarKeyFrameAnimation();
        flash.InsertKeyFrame(0.35f, 0.25f);
        flash.InsertKeyFrame(1, 1);
        flash.Duration = TimeSpan.FromMilliseconds(520);
        visual.StartAnimation("Opacity", flash);
        var show = ElementCompositionPreview.GetElementVisual(tag);
        var fade = show.Compositor.CreateScalarKeyFrameAnimation();
        fade.InsertKeyFrame(0, 0);
        fade.InsertKeyFrame(1, 1);
        fade.Duration = TimeSpan.FromMilliseconds(220);
        show.StartAnimation("Opacity", fade);
    }

    // ── Movimento ────────────────────────────────────────────────────────

    /// <summary>Ventoinhas giram só com a peça em destaque ou aberta: parado, nada se move.</summary>
    private void SpinFans()
    {
        var target = _zoomed ?? _hot;
        foreach (var (part, blades, fan) in _fans)
        {
            var visual = ElementCompositionPreview.GetElementVisual(blades);
            if (part != target || !Animations)
            {
                visual.StopAnimation("RotationAngleInDegrees");
                visual.RotationAngleInDegrees = 0;
                continue;
            }

            visual.CenterPoint = new Vector3((float)fan.X, (float)fan.Y, 0);
            var spin = visual.Compositor.CreateScalarKeyFrameAnimation();
            spin.InsertKeyFrame(1, 360, visual.Compositor.CreateLinearEasingFunction());
            spin.Duration = TimeSpan.FromSeconds(1.6);
            spin.IterationBehavior = AnimationIterationBehavior.Forever;
            visual.StartAnimation("RotationAngleInDegrees", spin);
        }
    }

    private void StopFans()
    {
        foreach (var (_, blades, _) in _fans)
        {
            ElementCompositionPreview.GetElementVisual(blades).StopAnimation("RotationAngleInDegrees");
        }
    }

    /// <summary>Uma vez por abertura do app: a placa-mãe se desenha, as peças aparecem e a placa de vídeo sai do encaixe.</summary>
    public void PlayEntrance()
    {
        if (_scene is null || !Animations || _listMode)
        {
            return;
        }

        _entering = true;
        var compositor = ElementCompositionPreview.GetElementVisual(this).Compositor;
        var easeOut = compositor.CreateCubicBezierEasingFunction(new Vector2(0.23f, 1), new Vector2(0.32f, 1));
        var drawer = compositor.CreateCubicBezierEasingFunction(new Vector2(0.32f, 0.72f), new Vector2(0, 1));
        void Fade(UIElement e, int delay, int ms)
        {
            var a = compositor.CreateScalarKeyFrameAnimation();
            a.InsertKeyFrame(0, 0);
            a.InsertKeyFrame(1, 1, easeOut);
            a.Duration = TimeSpan.FromMilliseconds(ms);
            a.DelayTime = TimeSpan.FromMilliseconds(delay);
            a.DelayBehavior = AnimationDelayBehavior.SetInitialValueBeforeDelay;
            ElementCompositionPreview.GetElementVisual(e).StartAnimation("Opacity", a);
        }

        void Slide(UIElement e, double fromY, int delay, int ms, CompositionEasingFunction ease)
        {
            ElementCompositionPreview.SetIsTranslationEnabled(e, true);
            var a = compositor.CreateVector3KeyFrameAnimation();
            a.InsertKeyFrame(0, new Vector3(0, (float)fromY, 0));
            a.InsertKeyFrame(1, Vector3.Zero, ease);
            a.Duration = TimeSpan.FromMilliseconds(ms);
            a.DelayTime = TimeSpan.FromMilliseconds(delay);
            a.DelayBehavior = AnimationDelayBehavior.SetInitialValueBeforeDelay;
            ElementCompositionPreview.GetElementVisual(e).StartAnimation("Translation", a);
        }

        foreach (var part in _scene.Parts)
        {
            Fade(_parts[part.Id], part.DelayMs, part.Role == MotionRole.Gpu ? 560 : 320);
            if (part.Role == MotionRole.Gpu)
            {
                Slide(_parts[part.Id], part.SlideFromY, part.DelayMs, 560, drawer);
            }
        }

        Fade(_world.Children[1], 380, 360);
        Fade(_leaders, 360, 360);
        int[] delays = [380, 440, 490, 530, 560, 580];
        var n = 0;
        foreach (var view in _labelViews.Values)
        {
            var delay = n < delays.Length ? delays[n] : 580 + ((n - 5) * 20);
            Fade(view, delay, 300);
            Slide(view, 4, delay, 300, easeOut);
            n++;
        }

        if (_outline is { } outline)
        {
            var length = 4000 / Math.Max(0.1, outline.StrokeThickness);
            outline.StrokeDashArray = [length, length];
            var draw = new DoubleAnimation { From = length * 0.45, To = 0, Duration = TimeSpan.FromMilliseconds(380), EnableDependentAnimation = true, EasingFunction = new CubicEase { EasingMode = EasingMode.EaseOut } };
            Storyboard.SetTarget(draw, outline);
            Storyboard.SetTargetProperty(draw, "StrokeDashOffset");
            var story = new Storyboard { Children = { draw } };
            story.Completed += (_, _) =>
            {
                story.Stop();
                outline.StrokeDashArray = null;
            };
            story.Begin();
        }
    }

    /// <summary>Qualquer interação termina a entrada na hora.</summary>
    public void FinishEntrance()
    {
        if (!_entering)
        {
            return;
        }

        _entering = false;
        foreach (var e in _parts.Values.Cast<UIElement>().Concat(_labelViews.Values).Append(_leaders).Append(_world.Children[1]))
        {
            var visual = ElementCompositionPreview.GetElementVisual(e);
            visual.StopAnimation("Opacity");
            visual.Opacity = 1;
            ElementCompositionPreview.SetIsTranslationEnabled(e, true); // sem isto a propriedade não existe e parar a animação lança
            visual.StopAnimation("Translation");
            visual.Properties.InsertVector3("Translation", Vector3.Zero);
        }

        if (_outline is not null)
        {
            _outline.StrokeDashArray = null;
        }
    }
}
