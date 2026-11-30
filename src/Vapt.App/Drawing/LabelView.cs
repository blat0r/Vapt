using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Automation;
using Microsoft.UI.Xaml.Controls;
using Microsoft.UI.Xaml.Media;
using Vapt.Core.Home;

namespace Vapt.Drawing;

/// <summary>O rótulo de uma peça: um botão com o nome, o número principal e o aviso em palavra e ícone.</summary>
public sealed partial class LabelView : Button
{
    private readonly TextBlock _name = Text(12, "TextFillColorSecondaryBrush");
    private readonly TextBlock _value;
    private readonly TextBlock _unit = Text(13, "TextFillColorSecondaryBrush");
    private readonly TextBlock _caption = Text(12, "TextFillColorSecondaryBrush");
    private readonly TextBlock _details = Text(12, "AccentTextFillColorPrimaryBrush");
    private readonly TextBlock _warning = Text(12, "SystemFillColorCautionBrush");
    private readonly StackPanel _warn = new() { Orientation = Orientation.Horizontal, Spacing = 5 };
    private readonly double _max;
    private PartLabel? _label;
    private bool _compact;
    private bool _hot;

    public LabelView(double maxWidth)
    {
        _max = maxWidth;
        MaxWidth = maxWidth;
        MinHeight = 24;
        MinWidth = 44;
        Padding = new Thickness(9, 5, 9, 6);
        HorizontalContentAlignment = HorizontalAlignment.Left;
        CornerRadius = new CornerRadius(10);
        _value = Ui.Tabular(Text(22, "TextFillColorPrimaryBrush"));
        _value.FontWeight = Microsoft.UI.Text.FontWeights.ExtraBold;
        _value.LineHeight = 25;
        _value.TextWrapping = TextWrapping.NoWrap;
        _unit.TextWrapping = TextWrapping.NoWrap;
        _unit.VerticalAlignment = VerticalAlignment.Bottom;
        _unit.Margin = new Thickness(4, 0, 0, 2);
        _caption.MaxLines = 2;
        _caption.TextTrimming = TextTrimming.CharacterEllipsis;
        _details.Text = "Detalhes ›";
        _warning.FontWeight = Microsoft.UI.Text.FontWeights.SemiBold;
        _warn.Children.Add(new FontIcon { Glyph = "", FontSize = 12, Foreground = (Brush)Application.Current.Resources["SystemFillColorCautionBrush"] });
        _warn.Children.Add(_warning);
        var line = new StackPanel { Orientation = Orientation.Horizontal, Children = { _value, _unit } };
        Content = new StackPanel { Children = { _name, line, _caption, _warn, _details } };
        // Fundo quase opaco da página: o traço por trás não atrapalha a leitura.
        Background = new SolidColorBrush(((SolidColorBrush)Application.Current.Resources["ApplicationPageBackgroundThemeBrush"]).Color) { Opacity = 0.92 };
    }

    public bool Warns => _label?.Warning is not null;

    public bool Compact
    {
        set
        {
            _compact = value;
            Arrange();
        }
    }

    /// <summary>Na lista, o rótulo ocupa a linha inteira.</summary>
    public bool Wide
    {
        set
        {
            MaxWidth = value ? double.PositiveInfinity : _max;
            Width = double.NaN;
            HorizontalAlignment = value ? HorizontalAlignment.Stretch : HorizontalAlignment.Left;
        }
    }

    public bool Hot
    {
        set
        {
            if (_hot != value)
            {
                _hot = value;
                Border();
            }
        }
    }

    /// <summary>Troca só os textos. Verdadeiro se o tamanho pode ter mudado.</summary>
    public bool Set(PartLabel label)
    {
        var old = _label;
        if (old == label)
        {
            return false;
        }

        _label = label;
        _name.Text = label.Name;
        Ui.SetText(_value, label.Value);
        _unit.Text = label.Unit;
        _caption.Text = label.Caption;
        _warning.Text = label.Warning ?? "";
        ToolTipService.SetToolTip(_caption, label.Caption.Length > 30 ? label.Caption : null);
        AutomationProperties.SetName(this, label.AccessibleName);
        Arrange();
        Border();
        return old is null || old.Value.Length != label.Value.Length || old.Unit != label.Unit || old.Caption != label.Caption || old.Warning != label.Warning;
    }

    private void Arrange()
    {
        var roomy = !_compact;
        _caption.Visibility = roomy && _caption.Text.Length > 0 ? Visibility.Visible : Visibility.Collapsed;
        _details.Visibility = roomy ? Visibility.Visible : Visibility.Collapsed;
        _warn.Visibility = Warns ? Visibility.Visible : Visibility.Collapsed;
        _value.FontSize = roomy ? 22 : 17;
        _value.LineHeight = roomy ? 25 : 20;
        Width = double.NaN;
    }

    private void Border() =>
        BorderBrush = (Brush)Application.Current.Resources[Warns ? "SystemFillColorCautionBrush" : _hot ? "AccentTextFillColorPrimaryBrush" : "ControlStrokeColorDefaultBrush"];

    private static TextBlock Text(double size, string brush) => new()
    {
        FontSize = size,
        Foreground = (Brush)Application.Current.Resources[brush],
        TextWrapping = TextWrapping.Wrap,
    };
}

/// <summary>Linha "nome … valor" do cartão e da ficha.</summary>
internal static class SheetRows
{
    public static Grid Build(SheetRow row, bool compact)
    {
        var grid = new Grid { ColumnSpacing = 12, Padding = compact ? new Thickness(0) : new Thickness(0, 7, 0, 7) };
        grid.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto, MaxWidth = 150 });
        grid.ColumnDefinitions.Add(new ColumnDefinition());
        var label = new TextBlock { Text = row.Label, FontSize = 13, TextWrapping = TextWrapping.Wrap, Foreground = (Brush)Application.Current.Resources["TextFillColorSecondaryBrush"] };
        var value = Ui.Tabular(new TextBlock
        {
            Text = row.Value,
            FontSize = 13,
            FontWeight = Microsoft.UI.Text.FontWeights.SemiBold,
            TextWrapping = TextWrapping.Wrap,
            TextAlignment = TextAlignment.Right,
            Foreground = (Brush)Application.Current.Resources[row.Warning ? "SystemFillColorCautionBrush" : "TextFillColorPrimaryBrush"],
        });
        Grid.SetColumn(value, 1);
        grid.Children.Add(label);
        grid.Children.Add(value);
        return grid;
    }
}
