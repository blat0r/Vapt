using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Automation;
using Microsoft.UI.Xaml.Automation.Peers;
using Microsoft.UI.Xaml.Controls;
using Microsoft.UI.Xaml.Input;
using Microsoft.UI.Xaml.Media;
using Vapt.Controls;
using Vapt.Core;
using Vapt.Core.Drawing;
using Vapt.Core.Hardware;
using Vapt.Core.Home;
using Vapt.Core.Perf;

namespace Vapt.Pages;

/// <summary>Início: o PC desenhado com as peças de verdade e, ao lado, o check-up ou a ficha da peça.</summary>
public sealed partial class HomePage : Page
{
    // Valem para o app aberto: voltar ao Início não refaz tudo nem repete a entrada.
    private static readonly InventoryService Service = new();
    private static readonly HashSet<string> Resolved = [];
    private static HealthReport? _report;
    private static DateTime _reportAt;
    private static bool _entrancePlayed;
    private static readonly HashSet<string> Fixing = [];
    private static Task<InventoryUpdate>? _refresh;
    private static string? _notice;
    private static Task<HealthReport>? _running;

    private readonly PartPane _pane = new();
    private readonly string _demo = DemoName();
    private Inventory _inventory = Inventory.Generic;
    private Dictionary<string, PartReading> _readings = [];
    private IReadOnlyList<Finding> _findings = [];
    private string? _findingsKey;
    private HomeSensors? _sensors;
    private Microsoft.UI.Dispatching.DispatcherQueueTimer? _tick;
    private Microsoft.UI.Dispatching.DispatcherQueueTimer? _scoreTimer;
    private string? _open;
    private static bool _repairing;
    private static HistoryEntry? _result;
    private bool _failed;
    private bool _hidden;
    private bool _live;
    private int? _score;

    public HomePage()
    {
        InitializeComponent();
        Ui.Tabular(ScoreText);
        PartHost.Children.Add(_pane);
        Pc.LabelOf = id => PartTexts.Label(id, _inventory, _readings, Open());
        Pc.CardRows = id => PartTexts.Hover(id, _inventory, _readings, Open());
        Pc.PartInvoked += OpenPart;
        Pc.OutsideTapped += () => ClosePart(keyboard: false);
        _pane.Back.Click += (_, _) => ClosePart(keyboard: false);
        _pane.Pause.Click += (_, _) =>
        {
            if (_sensors is not null)
            {
                _sensors.Paused = _pane.Pause.IsChecked == true;
            }
        };
        var esc = new KeyboardAccelerator { Key = Windows.System.VirtualKey.Escape };
        esc.Invoked += (_, e) =>
        {
            if (_open is not null)
            {
                ClosePart(keyboard: true);
                e.Handled = true;
            }
        };
        KeyboardAcceleratorPlacementMode = KeyboardAcceleratorPlacementMode.Hidden;
        KeyboardAccelerators.Add(esc);
        AddHandler(PointerPressedEvent, new PointerEventHandler((_, _) => Pc.FinishEntrance()), true);
        AddHandler(KeyDownEvent, new KeyEventHandler((_, _) => Pc.FinishEntrance()), true);
        Loaded += (_, _) => Attach();
        Unloaded += (_, _) => Detach();

        var known = Demo() ?? Service.Current;
        ShowInventory(known ?? Inventory.Generic);
    }

    private bool Motion => App.Settings.Animations switch
    {
        AnimationMode.System => new Windows.UI.ViewManagement.UISettings().AnimationsEnabled,
        _ => false,
    };

    // ── Vida da página ───────────────────────────────────────────────────

    private async void Attach()
    {
        _live = true;
        Pc.Animations = Motion;
        FooterText.Text = Footer();
        StartSensors();
        if (App.MainWindow is { } window)
        {
            window.VisibilityChanged += OnVisibility;
        }

        Welcome.DriverInstalled += OnDriver;
        History.Undone += OnUndone;

        _tick = DispatcherQueue.CreateTimer();
        _tick.Interval = TimeSpan.FromSeconds(5);
        _tick.Tick += (_, _) => DropStale();
        _tick.Start();
        ShowNotice();
        if (!_inventory.IsGeneric && !_entrancePlayed)
        {
            _entrancePlayed = true;
            // Depois do primeiro layout: a entrada parte da posição final das peças.
            DispatcherQueue.TryEnqueue(Pc.PlayEntrance);
        }

        _entrancePlayed = true;
#if DEBUG
        // Prévia: abre a ficha de uma peça sem clicar (capturas).
        if (Environment.GetCommandLineArgs().SkipWhile(a => a != "--peca").Skip(1).FirstOrDefault() is { } part)
        {
            DispatcherQueue.TryEnqueue(() => OpenPart(part, keyboard: true));
        }
#endif
        var check = RunCheckupAsync(force: false);
        if (_demo.Length == 0)
        {
            try
            {
                // Compartilhada: quem sai e volta durante a leitura das peças pega o mesmo resultado.
                var update = await (_refresh ??= Service.RefreshAsync());
                _notice = update.Notice;
                if (_live)
                {
                    ShowNotice();
                    if (!update.Current.SameAs(_inventory))
                    {
                        ShowInventory(update.Current);
                        StartSensors();
                    }
                }
            }
            catch (Exception ex)
            {
                _refresh = null;
                Log.Error("Leitura das peças.", ex);
            }
        }

        await check;
        if (_live && Welcome.Needed && XamlRoot is not null)
        {
            await SafeAsync(() => Welcome.RunAsync(XamlRoot));
        }
#if DEBUG
        else if (_live && Environment.GetCommandLineArgs().Contains("--corrigir"))
        {
            // Prévia da confirmação (nada é aplicado: ninguém clica).
            await SafeAsync(() => ConfirmAsync(Open().Where(f => f.Group == FindingGroup.Automatic).ToList()));
        }
#endif
    }

    private static async Task SafeAsync(Func<Task> run)
    {
        try
        {
            await run();
        }
        catch (Exception ex)
        {
            // Já havia outro diálogo aberto, ou a janela fechou no meio.
            Log.Warn("Diálogo do Início: " + ex.Message);
        }
    }

    private void Detach()
    {
        _live = false;
        _tick?.Stop();
        _scoreTimer?.Stop();
        StopSensors();
        SensorHub.SetBackground(false);
        if (App.MainWindow is { } window)
        {
            window.VisibilityChanged -= OnVisibility;
        }

        Welcome.DriverInstalled -= OnDriver;
        History.Undone -= OnUndone;
    }

    private void OnDriver() => DispatcherQueue.TryEnqueue(() =>
    {
        if (_live)
        {
            ShowPermission();
            StartSensors();
        }
    });

    /// <summary>Desfeito em qualquer tela: volta a ser um ponto em aberto.</summary>
    private void OnUndone(string id) => DispatcherQueue.TryEnqueue(() =>
    {
        if (_live)
        {
            RefreshFindings();
        }
    });

    static HomePage() => History.Undone += id =>
    {
        // Vale mesmo com o Início fechado (o desfazer das Configurações).
        Resolved.Remove(id);
        _result = null;
    };

    private void OnVisibility(object sender, WindowVisibilityChangedEventArgs e)
    {
        _hidden = !e.Visible;
        SensorHub.SetBackground(_hidden);
        if (_sensors is not null)
        {
            _sensors.Background = _hidden;
        }

        // Escondido, nada é redesenhado; ao voltar, começa de leituras novas.
        if (_hidden)
        {
            _tick?.Stop();
        }
        else
        {
            _tick?.Start();
        }
    }

    private void StartSensors()
    {
        StopSensors();
        if (!_live || _inventory.IsGeneric)
        {
            return;
        }

        if (_demo.Length > 0)
        {
            OnReadings(DemoReadings());
            return;
        }

        _sensors = new HomeSensors(_inventory) { Paused = _pane.Pause.IsChecked == true, Background = _hidden };
        _sensors.Updated += OnSensors;
    }

    private void StopSensors()
    {
        if (_sensors is { } s)
        {
            s.Updated -= OnSensors;
            s.Dispose();
            _sensors = null;
        }
    }

    private void OnSensors(IReadOnlyDictionary<string, PartReading> readings) => DispatcherQueue.TryEnqueue(() =>
    {
        if (_live && !_hidden)
        {
            OnReadings(readings);
        }
    });

    private void OnReadings(IReadOnlyDictionary<string, PartReading> readings)
    {
        _readings = new Dictionary<string, PartReading>(readings);
        RefreshFindings();
        Pc.UpdateTexts();
        if (_open is { } id)
        {
            _pane.Update(PartTexts.Sheet(id, _inventory, _readings, Open()));
        }
    }

    /// <summary>Voltando da suspensão ou com uma fonte travada: número velho não fica na tela como se fosse de agora.</summary>
    private void DropStale()
    {
        FooterText.Text = Footer();
        if (_demo.Length > 0 || _sensors is null or { Paused: true })
        {
            return;
        }

        var now = DateTime.UtcNow;
        if (_readings.Values.Any(r => ReadingRules.Stale(r.At, now)))
        {
            OnReadings(_readings.Where(r => !ReadingRules.Stale(r.Value.At, now)).ToDictionary(r => r.Key, r => r.Value));
        }
    }

    private static string Footer()
    {
        if (DemoName().Length > 0)
        {
            return "PC de exemplo"; // as capturas do projeto não mostram o PC de ninguém
        }

        var up = SystemInfo.Uptime;
        return $"{Environment.MachineName} · {SystemInfo.WindowsVersion} · ligado há {(up.TotalDays >= 1 ? $"{(int)up.TotalDays} d " : "")}{up.Hours} h {up.Minutes} min";
    }

    // ── Peças ────────────────────────────────────────────────────────────

    private void ShowInventory(Inventory inventory)
    {
        var lost = _open;
        _inventory = inventory;
        _readings = [];
        TitleText.Text = inventory.Kind switch { MachineKind.Laptop => "Seu notebook", MachineKind.Virtual => "Sua máquina virtual", _ => "Seu PC" };
        SummaryText.Text = inventory.IsGeneric ? "" : PartTexts.Summary(inventory) + (inventory.Kind == MachineKind.Virtual ? ". Sensores não existem em máquina virtual." : "");
        var scene = SceneLayout.Build(inventory);
        var order = PartTexts.Order(inventory);
        var extras = scene.Overflow.Concat(inventory.Listed.Count > 0 ? [$"+{inventory.Listed.Count} {(inventory.Listed.Count == 1 ? "fora do desenho" : "fora do desenho")}"] : Array.Empty<string>()).ToList();
        OverflowLink.Content = string.Join(" · ", extras);
        OverflowLink.Visibility = extras.Count > 0 ? Visibility.Visible : Visibility.Collapsed;
        ToolTipService.SetToolTip(OverflowLink, inventory.Listed.Count > 0 ? string.Join("\n", inventory.Listed) : null);
        Pc.Show(scene, order, waiting: inventory.IsGeneric);
        RefreshFindings();
        ShowPermission();
        if (lost is not null)
        {
            // A peça aberta sumiu (placa externa desligada): volta ao PC inteiro. Se continua, reabre.
            _open = null;
            if (order.Contains(lost))
            {
                OpenPart(lost, keyboard: true);
            }
            else
            {
                Resume();
                ShowAside(part: false);
            }
        }
    }

    private void Resume()
    {
        _pane.Pause.IsChecked = false;
        if (_sensors is not null)
        {
            _sensors.Paused = false;
        }
    }

    private void ShowPermission()
    {
        var missing = _demo.Length == 0 && !_inventory.IsGeneric && _inventory.Kind != MachineKind.Virtual && (!Elevation.IsAdministrator || !SensorHub.PawnIoInstalled);
        if (!missing || (Elevation.IsAdministrator && !SensorHub.CanOfferPawnIo) || AppState.Load().PermissionDismissed)
        {
            PermissionBar.IsOpen = false;
            return;
        }

        var allow = new Button { Content = "Permitir" };
        allow.Click += async (_, _) => await SafeAsync(() => Welcome.AskPermissionAsync(XamlRoot));
        PermissionBar.Message = "Algumas leituras precisam de permissão.";
        PermissionBar.ActionButton = allow;
        PermissionBar.IsOpen = true;
        PermissionBar.CloseButtonClick -= OnPermissionClosed;
        PermissionBar.CloseButtonClick += OnPermissionClosed;
    }

    private void OnPermissionClosed(InfoBar sender, object args)
    {
        AppState.Change(s => s with { PermissionDismissed = true });
    }

    private void ShowNotice()
    {
        NoticeBar.Message = _notice ?? "";
        NoticeBar.IsOpen = _notice is not null;
    }

    private void OnOverflow(object sender, RoutedEventArgs e) => App.MainWindow?.NavigateTo("system");

    private void OpenPart(string id, bool keyboard)
    {
        if (_inventory.IsGeneric)
        {
            return;
        }

        _open = id;
        ShowAside(part: true);
        _pane.Show(PartTexts.Sheet(id, _inventory, _readings, Open()));
        Pc.Zoom(id, animate: !keyboard);
        if (keyboard)
        {
            _pane.Back.Focus(FocusState.Keyboard);
        }
    }

    private void ClosePart(bool keyboard)
    {
        if (_open is not { } id)
        {
            return;
        }

        _open = null;
        Resume();
        ShowAside(part: false);
        Pc.Zoom(null, animate: !keyboard);
        Pc.FocusLabel(id, keyboard);
    }

    private void ShowAside(bool part)
    {
        Checkup.Visibility = part ? Visibility.Collapsed : Visibility.Visible;
        PartHost.Visibility = part ? Visibility.Visible : Visibility.Collapsed;
        AsideScroll.ChangeView(null, 0, null, true);
        if (Motion)
        {
            var target = part ? (FrameworkElement)PartHost : Checkup;
            var slide = new TranslateTransform();
            target.RenderTransform = slide;
            var story = new Microsoft.UI.Xaml.Media.Animation.Storyboard();
            var ease = new Microsoft.UI.Xaml.Media.Animation.CubicEase { EasingMode = Microsoft.UI.Xaml.Media.Animation.EasingMode.EaseOut };
            var move = new Microsoft.UI.Xaml.Media.Animation.DoubleAnimation { From = 8, To = 0, Duration = TimeSpan.FromMilliseconds(220), EasingFunction = ease };
            Microsoft.UI.Xaml.Media.Animation.Storyboard.SetTarget(move, slide);
            Microsoft.UI.Xaml.Media.Animation.Storyboard.SetTargetProperty(move, "X");
            var fade = new Microsoft.UI.Xaml.Media.Animation.DoubleAnimation { From = 0, To = 1, Duration = TimeSpan.FromMilliseconds(220), EasingFunction = ease };
            Microsoft.UI.Xaml.Media.Animation.Storyboard.SetTarget(fade, target);
            Microsoft.UI.Xaml.Media.Animation.Storyboard.SetTargetProperty(fade, "Opacity");
            story.Children.Add(move);
            story.Children.Add(fade);
            story.Begin();
        }
    }

    // ── Check-up ─────────────────────────────────────────────────────────

    private async void OnRescan(object sender, RoutedEventArgs e) => await RunCheckupAsync(force: true);

    private async Task RunCheckupAsync(bool force)
    {
        if (!force && _report is not null && DateTime.UtcNow - _reportAt < TimeSpan.FromMinutes(5))
        {
            RefreshFindings();
            return;
        }

        if (App.Busy)
        {
            return;
        }

        _failed = false;
        _result = null;
        ShowResult();
        _scoreTimer?.Stop();
        FixAllButton.IsEnabled = false;
        RescanButton.IsEnabled = false;
        ScoreRing.IsIndeterminate = true;
        Ui.SetText(ScoreText, "");
        VerdictText.Text = "Analisando seu PC…";
        HeroText.Text = "Arquivos inúteis, apps de fábrica, inicialização, privacidade e espaço.";
        FindingsPanel.Children.Clear();
        _findingsKey = null;
        _score = null;
        try
        {
            // Sair do Início não cancela: quem voltar pega o mesmo resultado.
            var run = _running ??= Task.Run(() => HealthCheck.RunAsync());
            var report = await run;
            if (ReferenceEquals(_running, run))
            {
                _running = null;
                Resolved.Clear();
                _report = report;
                _reportAt = DateTime.UtcNow;
            }

            if (_live)
            {
                RefreshFindings();
            }
        }
        catch (Exception ex)
        {
            _running = null;
            _failed = true;
            Log.Error("Check-up.", ex);
            VerdictText.Text = "O check-up não terminou";
            HeroText.Text = ex.Message;
            ScoreRing.IsIndeterminate = false;
        }
        finally
        {
            RescanButton.IsEnabled = true;
        }
    }

    /// <summary>O que ainda está em aberto: fonte única da nota, do selo do menu, do âmbar e da lista.</summary>
    private List<Finding> Open() => _findings.Where(f => !Resolved.Contains(f.Id)).ToList();

    private void RefreshFindings()
    {
        _findings = PartFindings.Merge(_report?.Findings ?? [], PartFindings.From(_inventory, _readings), _inventory);
        if (_report is null || _running is not null || _failed || _repairing)
        {
            return;
        }

        var key = string.Join("|", _findings.Select(f => f.Id + f.Title + Resolved.Contains(f.Id)));
        if (key == _findingsKey)
        {
            return;
        }

        ShowScore();
        Rebuild();
        ShowResult();
    }

    private void ShowScore()
    {
        var report = HealthReport.Of(Open());
        ScoreRing.IsIndeterminate = false;
        VerdictText.Text = report.Verdict;
        var auto = report.Findings.Count(f => f.Group == FindingGroup.Automatic);
        HeroText.Text = report.Problems == 0 ? "Não achei nada para corrigir." : auto > 0 ? "Seus arquivos, senhas e jogos não são tocados." : "Cada item mostra o que fazer.";
        FixAllButton.IsEnabled = auto > 0 && !_repairing;
        FixAllText.Text = auto == 0 ? "Nada para corrigir sozinho" : auto == 1 ? "Corrigir 1 coisa" : $"Corrigir {auto} coisas";
        App.MainWindow?.SetHomeBadge(report.Problems);
        SetScore(report.Score);
    }

    private void SetScore(int score)
    {
        var from = _score ?? 0;
        _score = score;
        _scoreTimer?.Stop();
        if (!Motion || from == score)
        {
            ScoreRing.Value = score;
            Ui.SetText(ScoreText, score.ToString());
            return;
        }

        // Anel e número sobem juntos (ease-out), 700 ms.
        var began = DateTime.UtcNow;
        _scoreTimer = DispatcherQueue.CreateTimer();
        _scoreTimer.Interval = TimeSpan.FromMilliseconds(16);
        _scoreTimer.Tick += (t, _) =>
        {
            var p = Math.Min(1, (DateTime.UtcNow - began).TotalMilliseconds / 700);
            var v = from + ((score - from) * (1 - Math.Pow(1 - p, 3)));
            ScoreRing.Value = v;
            Ui.SetText(ScoreText, ((int)Math.Round(v)).ToString());
            if (p >= 1)
            {
                t.Stop();
            }
        };
        _scoreTimer.Start();
    }

    private void AddGroup(string title, FindingGroup group)
    {
        var list = _findings.Where(f => f.Group == group).ToList();
        if (list.Count == 0)
        {
            return;
        }

        var header = new TextBlock { Text = title, Style = (Style)Application.Current.Resources["SectionHeaderStyle"], Margin = new Thickness(0, 20, 0, 2) };
        AutomationProperties.SetHeadingLevel(header, AutomationHeadingLevel.Level3);
        FindingsPanel.Children.Add(header);
        foreach (var f in list)
        {
            FindingsPanel.Children.Add(Row(f));
        }
    }

    private Grid Row(Finding f)
    {
        var grid = new Grid { ColumnSpacing = 10, Padding = new Thickness(0, 11, 0, 11), BorderThickness = new Thickness(0, 0, 0, 1), BorderBrush = (Brush)Application.Current.Resources["DividerStrokeColorDefaultBrush"], Tag = f.Id };
        grid.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
        grid.ColumnDefinitions.Add(new ColumnDefinition());
        var important = f.Word is not null || f.Level == FindingLevel.Important;
        grid.Children.Add(new FontIcon
        {
            Glyph = f.Word is not null ? "" : f.Glyph,
            FontSize = 16,
            VerticalAlignment = VerticalAlignment.Top,
            Margin = new Thickness(0, 2, 0, 0),
            Foreground = (Brush)Application.Current.Resources[important ? "SystemFillColorCautionBrush" : "TextFillColorSecondaryBrush"],
        });
        var text = new StackPanel { Spacing = 2 };
        Grid.SetColumn(text, 1);
        text.Children.Add(new TextBlock { Text = f.Title, TextWrapping = TextWrapping.Wrap, FontWeight = Microsoft.UI.Text.FontWeights.SemiBold });
        text.Children.Add(new TextBlock { Text = f.Detail, TextWrapping = TextWrapping.Wrap, FontSize = 13, Foreground = (Brush)Application.Current.Resources["TextFillColorSecondaryBrush"] });
        var actions = new StackPanel { Orientation = Orientation.Horizontal, Spacing = 8, Margin = new Thickness(0, 6, 0, 0) };
        text.Children.Add(actions);
        grid.Children.Add(text);
        FillActions(f, actions);
        return grid;
    }

    private void FillActions(Finding f, StackPanel actions)
    {
        actions.Children.Clear();
        if (Resolved.Contains(f.Id))
        {
            actions.Children.Add(Done("Resolvido"));
            return;
        }

        if (Fixing.Contains(f.Id))
        {
            actions.Children.Add(new ProgressRing { IsActive = true, Width = 20, Height = 20 });
            return;
        }

        var canFix = f.Fix is not null && (!f.NeedsAdmin || Elevation.IsAdministrator);
        if (canFix)
        {
            var fix = new Button { Content = f.FixLabel ?? "Corrigir" };
            AutomationProperties.SetName(fix, $"{f.FixLabel ?? "Corrigir"}: {f.Title}");
            fix.Click += async (_, _) => await SafeAsync(() => FixOneAsync(f));
            actions.Children.Add(fix);
        }

        if (f.Page is { } page)
        {
            var label = canFix ? "Detalhes" : f.FixLabel is null or "Desligar" ? "Abrir" : f.FixLabel;
            var go = new Button { Content = label };
            AutomationProperties.SetName(go, $"{label}: {f.Title}");
            go.Click += (_, _) => App.MainWindow?.NavigateTo(page);
            actions.Children.Add(go);
        }
    }

    /// <summary>Um item só também mostra antes o que vai mudar.</summary>
    private async Task FixOneAsync(Finding f)
    {
        if (!App.Busy && _running is null && await FreshAsync() && await ConfirmAsync([f]) is { Count: > 0 } chosen)
        {
            await RepairAsync(chosen);
        }
    }

    /// <summary>Lista velha: analisa de novo antes, para a confirmação prometer o tamanho certo.</summary>
    private async Task<bool> FreshAsync()
    {
        if (DateTime.UtcNow - _reportAt < TimeSpan.FromMinutes(15))
        {
            return true;
        }

        await RunCheckupAsync(force: true);
        if (_live)
        {
            HeroText.Text = "Analisei de novo, porque a lista era antiga. Confira e clique outra vez.";
        }

        return false;
    }

    private async void OnFixAll(object sender, RoutedEventArgs e)
    {
        var list = Open().Where(f => f.Group == FindingGroup.Automatic).ToList();
        if (list.Count == 0 || App.Busy || _running is not null)
        {
            return;
        }

        await SafeAsync(async () =>
        {
            if (await FreshAsync() && await ConfirmAsync(list) is { Count: > 0 } chosen)
            {
                await RepairAsync(chosen);
            }
        });
    }

    /// <summary>Mostra o que vai mudar, com caixinhas. Devolve o que a pessoa deixou marcado.</summary>
    private async Task<List<Finding>> ConfirmAsync(List<Finding> list)
    {
        var body = new StackPanel { Spacing = 10, MaxWidth = 460 };
        var checks = new List<(Finding Finding, CheckBox Box)>();
        foreach (var f in list)
        {
            var box = new CheckBox { IsChecked = f.Id != "recycle", Content = new TextBlock { Text = f.Promise ?? f.Title, TextWrapping = TextWrapping.Wrap } };
            AutomationProperties.SetName(box, f.Promise ?? f.Title);
            checks.Add((f, box));
            body.Children.Add(box);
        }

        var notes = new List<string>();
        if (list.All(f => f.Id != "recycle"))
        {
            notes.Add("Seus documentos, fotos, senhas e jogos não são tocados.");
        }

        if (RestorePointWanted(list))
        {
            notes.Add("Antes, o Vapt cria um ponto de volta.");
        }

        if (notes.Count > 0)
        {
            body.Children.Add(Ui.Text(string.Join(" ", notes), secondary: true));
        }

        var dialog = new ContentDialog
        {
            XamlRoot = XamlRoot,
            Title = list.Count == 1 ? "Corrigir 1 coisa?" : $"Corrigir {list.Count} coisas?",
            Content = new ScrollViewer { Content = body },
            PrimaryButtonText = "Corrigir",
            CloseButtonText = "Cancelar",
            // Se apaga arquivos, o Enter não confirma sozinho.
            DefaultButton = list.All(f => f.Tweaks.Count > 0) ? ContentDialogButton.Primary : ContentDialogButton.Close,
            RequestedTheme = ElementTheme.Dark,
        };
        void Update() => dialog.IsPrimaryButtonEnabled = checks.Any(c => c.Box.IsChecked == true);
        foreach (var (_, box) in checks)
        {
            box.Click += (_, _) => Update();
        }

        Update();
        return await dialog.ShowAsync() == ContentDialogResult.Primary ? checks.Where(c => c.Box.IsChecked == true).Select(c => c.Finding).ToList() : [];
    }

    private static bool RestorePointWanted(IReadOnlyList<Finding> list) =>
        TweakList.RestorePointPending && list.Any(f => f.Tweaks.Count > 0);

    /// <summary>Conserta um por um, mostra o andamento em cada linha e guarda no histórico.</summary>
    private async Task RepairAsync(IReadOnlyList<Finding> list)
    {
        // Um conserto de cada vez, mesmo saindo do Início e voltando.
        if (_running is not null || App.Busy || list.Count == 0)
        {
            return;
        }

        var busy = App.BeginBusy();
        _repairing = true;
        foreach (var f in list)
        {
            Fixing.Add(f.Id);
        }

        _result = null;
        ShowResult();
        Rebuild();
        FixAllButton.IsEnabled = false;
        RescanButton.IsEnabled = false;
        var done = new List<HistoryItem>();
        var when = DateTime.UtcNow;
        try
        {
            if (RestorePointWanted(list) && !await TweakList.EnsureRestorePointAsync())
            {
                // Sem o ponto, só continua com um "sim". Saiu do Início no meio: não aplica nada.
                if (!_live || !await Ui.ConfirmAsync(XamlRoot, "Sem ponto de restauração", "Não deu para criar o ponto (a Proteção do Sistema pode estar desligada). Os ajustes ainda podem ser desfeitos pelo Vapt. Continuar?", "Continuar"))
                {
                    return;
                }

                TweakList.AcceptWithoutRestorePoint();
            }

            foreach (var f in list)
            {
                if (_live)
                {
                    VerdictText.Text = $"Corrigindo {done.Count + 1} de {list.Count}…";
                    HeroText.Text = f.Title;
                }

                HistoryItem item;
                f.Applied.Clear();
                f.Freed = 0;
                try
                {
                    var result = await f.Fix!(CancellationToken.None);
                    Resolved.Add(f.Id);
                    item = new HistoryItem(f.Id, f.Title, result, true, [.. f.Applied], f.Freed);
                    Log.Info($"Check-up: {f.Id} corrigido ({result}).");
                }
                catch (Exception ex)
                {
                    Log.Error($"Check-up: corrigir {f.Id}.", ex);
                    item = new HistoryItem(f.Id, f.Title, History.Explain(ex), false, [.. f.Applied], f.Freed);
                }

                done.Add(item);
                // Gravado item a item: o que já foi feito nunca fica sem registro.
                var entry = new HistoryEntry(when, [.. done]);
                _result = entry;
                await Task.Run(() => History.Default.Update(entry));
                Fixing.Remove(f.Id);
                if (_live)
                {
                    Rebuild();
                    if (item.Ok)
                    {
                        Pc.Pulse(f.PartId ?? PartFor(f));
                        await Task.Delay(Motion ? 520 : 0);
                    }
                }
            }
        }
        finally
        {
            foreach (var f in list)
            {
                Fixing.Remove(f.Id);
            }

            _repairing = false;
            busy.Dispose();
            if (_live)
            {
                RescanButton.IsEnabled = true;
                Rebuild();
                ShowScore();
                ShowResult();
                Pc.UpdateTexts();
            }
        }
    }

    /// <summary>Onde a animação mostra o conserto: limpeza no disco do sistema, o resto no processador.</summary>
    private string PartFor(Finding f) => f.Tweaks.Count == 0 ? _inventory.Drives.FirstOrDefault(PartFindings.IsSystem)?.Id ?? "cpu" : "cpu";

    private void Rebuild()
    {
        _findingsKey = string.Join("|", _findings.Select(f => f.Id + f.Title + Resolved.Contains(f.Id)));
        FindingsPanel.Children.Clear();
        AddGroup("Corrijo para você", FindingGroup.Automatic);
        AddGroup("Precisa de você", FindingGroup.NeedsYou);
        AddGroup("Bom saber", FindingGroup.Information);
    }

    /// <summary>O cartão do fim: o que foi feito, com desfazer e tentar de novo.</summary>
    private void ShowResult()
    {
        ResultHost.Children.Clear();
        ResultHost.Visibility = _result is null ? Visibility.Collapsed : Visibility.Visible;
        if (_result is not { } entry)
        {
            return;
        }

        var text = Ui.Text(History.Summary(entry.Items));
        AutomationProperties.SetLiveSetting(text, AutomationLiveSetting.Polite);
        ResultHost.Children.Add(text);
        var undoable = entry.Items.Where(i => !i.Undone && i.Tweaks.Count > 0).ToList();
        if (undoable.Count > 0)
        {
            var undo = new Button { Content = "Desfazer os ajustes" };
            undo.Click += async (_, _) =>
            {
                undo.IsEnabled = false;
                try
                {
                    var back = 0;
                    foreach (var item in undoable)
                    {
                        back += await History.Default.UndoAsync(entry, item);
                    }

                    _result = null;
                    ShowResult();
                    Rebuild();
                    ShowScore();
                    HeroText.Text = back > 0 ? "Desfeito: os ajustes voltaram ao que eram." : "Os ajustes já não estavam aplicados pelo Vapt.";
                }
                catch (Exception ex)
                {
                    Log.Error("Desfazer o conserto.", ex);
                    undo.IsEnabled = true;
                    text.Text = "Não deu para desfazer: " + History.Explain(ex) + ".";
                }
            };
            ResultHost.Children.Add(undo);
        }

        var failed = entry.Items.Where(i => !i.Ok).Select(i => i.Id).ToHashSet();
        if (failed.Count > 0)
        {
            var again = new Button { Content = "Tentar de novo" };
            again.Click += async (_, _) => await SafeAsync(async () =>
            {
                var retry = Open().Where(f => failed.Contains(f.Id) && f.Fix is not null).ToList();
                if (retry.Count > 0 && !App.Busy && await FreshAsync() && await ConfirmAsync(retry) is { Count: > 0 } chosen)
                {
                    await RepairAsync(chosen);
                }
            });
            ResultHost.Children.Add(again);
        }

        var history = new HyperlinkButton { Content = "Ver o histórico", Padding = new Thickness(0) };
        history.Click += (_, _) => App.MainWindow?.NavigateTo("settings");
        ResultHost.Children.Add(history);
    }

    private static FrameworkElement Done(string text)
    {
        var panel = new StackPanel { Orientation = Orientation.Horizontal, Spacing = 8 };
        panel.Children.Add(new FontIcon { Glyph = "", FontSize = 14, Foreground = (Brush)Application.Current.Resources["SystemFillColorSuccessBrush"] });
        panel.Children.Add(new TextBlock { Text = text, Foreground = (Brush)Application.Current.Resources["TextFillColorSecondaryBrush"] });
        return panel;
    }

    // ── Tamanhos ─────────────────────────────────────────────────────────

    private void OnSizeChanged(object sender, SizeChangedEventArgs e)
    {
        var narrow = e.NewSize.Width < 700;
        HintText.Visibility = e.NewSize.Height < 560 ? Visibility.Collapsed : Visibility.Visible;
        Grid.SetColumn(AsideArea, narrow ? 0 : 1);
        Grid.SetRow(AsideArea, narrow ? 1 : 0);
        AsideColumn.Width = new GridLength(narrow ? 0 : e.NewSize.Width < 900 ? 280 : 320);
        AsideArea.BorderThickness = narrow ? new Thickness(0, 1, 0, 0) : new Thickness(1, 0, 0, 0);
        AsideScroll.VerticalScrollMode = narrow ? ScrollMode.Disabled : ScrollMode.Auto;
        AsideScroll.VerticalScrollBarVisibility = narrow ? ScrollBarVisibility.Disabled : ScrollBarVisibility.Auto;
        SceneRow.Height = narrow ? new GridLength(Math.Max(420, e.NewSize.Height)) : new GridLength(1, GridUnitType.Star);
        // Abaixo disto o desenho não cabe: a página rola em vez de cortar.
        Layout.Height = narrow ? double.NaN : Math.Max(e.NewSize.Height, 430);
    }

    // ── Prévia de outros PCs (só na compilação de desenvolvimento) ───────

    private static string DemoName()
    {
#if DEBUG
        return Environment.GetCommandLineArgs().SkipWhile(a => a != "--pc").Skip(1).FirstOrDefault() ?? "";
#else
        return "";
#endif
    }

    private Inventory? Demo() => DemoPcs.All.TryGetValue(_demo, out var raw) ? InventoryRules.Build(raw, null) : null;

    private Dictionary<string, PartReading> DemoReadings()
    {
        var now = DateTime.UtcNow;
        const long gb = 1024L * 1024 * 1024;
        var map = new Dictionary<string, PartReading>();
        foreach (var c in _inventory.Cpus)
        {
            map[c.Id] = new() { At = now, Temp = _inventory.Kind == MachineKind.Virtual ? null : 58, Load = 32, ClockMHz = 4400, PowerW = 41 };
        }

        foreach (var (g, k) in _inventory.Gpus.Select((g, k) => (g, k)))
        {
            map[g.Id] = new() { At = now, Temp = 62 - (k * 11), Load = 22, ClockMHz = 1807, PowerW = 62, PowerLimitW = 170, Used = (long)(2.4 * gb), Total = g.DedicatedBytes, Fans = g.Laptop ? [] : [.. Enumerable.Repeat(45.0, g.FansDrawn)] };
        }

        map["ram"] = new() { At = now, Used = _inventory.Ram.Bytes * 6 / 10, Total = _inventory.Ram.Bytes, Load = 60 };
        foreach (var (d, k) in _inventory.Drives.Select((d, k) => (d, k)))
        {
            map[d.Id] = d.Letters.Count == 0 ? new() { At = now } : new() { At = now, Free = d.Size * (k == 1 ? 7 : 39) / 100, Total = d.Size };
        }

        map["battery"] = new() { At = now, Load = 84, State = "carregando" };
        return map;
    }
}
