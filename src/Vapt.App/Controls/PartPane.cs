using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Automation;
using Microsoft.UI.Xaml.Automation.Peers;
using Microsoft.UI.Xaml.Controls;
using Microsoft.UI.Xaml.Controls.Primitives;
using Microsoft.UI.Xaml.Media;
using Vapt.Core.Home;
using Vapt.Drawing;

namespace Vapt.Controls;

/// <summary>Ficha curta da peça, no lugar do check-up.</summary>
public sealed partial class PartPane : StackPanel
{
    private readonly TextBlock _title;
    private readonly TextBlock _model;
    private readonly StackPanel _rows = new();
    private readonly List<(string Label, TextBlock Value)> _values = [];
    private readonly Border _note;
    private readonly TextBlock _noteText;
    private readonly StackPanel _actions = new() { Spacing = 6, Margin = new Thickness(0, 14, 0, 0) };
    private readonly TextBlock _spoken = new() { Opacity = 0, FontSize = 1, Height = 1 };

    public PartPane()
    {
        Back = new Button { Content = "‹ Ver o PC inteiro", Margin = new Thickness(0, 0, 0, 14) };
        _title = Ui.Text("", "SubtitleTextBlockStyle");
        AutomationProperties.SetHeadingLevel(_title, AutomationHeadingLevel.Level2);
        _model = Ui.Text("", secondary: true);
        _noteText = Ui.Text("");
        _noteText.FontSize = 13;
        _note = new Border { Style = (Style)Application.Current.Resources["CardBorderStyle"], Padding = new Thickness(12, 10, 12, 10), Margin = new Thickness(0, 12, 0, 0), Child = _noteText };
        Pause = new ToggleButton { Content = "Pausar leituras", Margin = new Thickness(0, 10, 0, 0) };
        AutomationProperties.SetLiveSetting(_spoken, AutomationLiveSetting.Polite);
        foreach (var e in new UIElement[] { Back, _title, _model, _rows, _note, _actions, Pause, _spoken })
        {
            Children.Add(e);
        }

        _rows.Margin = new Thickness(0, 12, 0, 0);
    }

    public Button Back { get; }

    public ToggleButton Pause { get; }

    public void Show(PartSheet sheet)
    {
        Fill(sheet, rebuild: true);
        _actions.Children.Clear();
        foreach (var (label, tag) in sheet.Actions)
        {
            var b = new Button
            {
                Content = new TextBlock { Text = label, TextWrapping = TextWrapping.Wrap },
                HorizontalAlignment = HorizontalAlignment.Stretch,
                HorizontalContentAlignment = HorizontalAlignment.Left,
            };
            AutomationProperties.SetName(b, label);
            b.Click += (_, _) => App.MainWindow?.NavigateTo(tag);
            _actions.Children.Add(b);
        }

        // Um anúncio só, ao abrir: os números que mudam não são lidos sozinhos.
        _spoken.Text = $"Ficha aberta: {sheet.Title}";
        DispatcherQueue.TryEnqueue(() => FrameworkElementAutomationPeer.CreatePeerForElement(_spoken)?.RaiseAutomationEvent(AutomationEvents.LiveRegionChanged));
    }

    /// <summary>Atualiza os números sem recriar nada (só refaz se as linhas mudaram).</summary>
    public void Update(PartSheet sheet) => Fill(sheet, rebuild: !sheet.Rows.Select(r => r.Label).SequenceEqual(_values.Select(v => v.Label)));

    private void Fill(PartSheet sheet, bool rebuild)
    {
        _title.Text = sheet.Title;
        _model.Text = sheet.Model;
        _model.Visibility = sheet.Model.Length > 0 ? Visibility.Visible : Visibility.Collapsed;
        _noteText.Text = sheet.Note ?? "";
        _note.Visibility = sheet.Note is null ? Visibility.Collapsed : Visibility.Visible;
        if (rebuild)
        {
            _rows.Children.Clear();
            _values.Clear();
            foreach (var row in sheet.Rows)
            {
                var grid = SheetRows.Build(row, compact: false);
                grid.BorderBrush = (Brush)Application.Current.Resources["DividerStrokeColorDefaultBrush"];
                grid.BorderThickness = new Thickness(0, 1, 0, 0);
                _rows.Children.Add(grid);
                _values.Add((row.Label, (TextBlock)grid.Children[1]));
            }

            return;
        }

        for (var i = 0; i < sheet.Rows.Count; i++)
        {
            Ui.SetText(_values[i].Value, sheet.Rows[i].Value);
            _values[i].Value.Foreground = (Brush)Application.Current.Resources[sheet.Rows[i].Warning ? "SystemFillColorCautionBrush" : "TextFillColorPrimaryBrush"];
        }
    }
}
