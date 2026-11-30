using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;

namespace Vapt.Controls;

/// <summary>O Monograma do Vapt desenhado em XAML, para a barra de título. Decorativo: o leitor de tela não o anuncia.</summary>
public sealed partial class MonogramaGlyph : UserControl
{
    private const double DefaultSize = 28;

    /// <summary>A partir deste lado o V vira contorno com marca de cota e o raio ganha o ponto de solda.</summary>
    private const double DetailedFrom = 40;

    public static readonly DependencyProperty SizeProperty = DependencyProperty.Register(
        nameof(Size), typeof(double), typeof(MonogramaGlyph),
        new PropertyMetadata(DefaultSize, (d, _) => ((MonogramaGlyph)d).ApplySize()));

    public MonogramaGlyph()
    {
        InitializeComponent();
        ApplySize();
    }

    /// <summary>Lado do glifo em pixels (o desenho é quadrado). Valor inválido (NaN, zero ou negativo) usa 28.</summary>
    public double Size
    {
        get => (double)GetValue(SizeProperty);
        set => SetValue(SizeProperty, value);
    }

    private void ApplySize()
    {
        var size = double.IsFinite(Size) && Size > 0 ? Size : DefaultSize;
        Box.Width = size;
        Box.Height = size;

        var detailed = size >= DetailedFrom;
        BoltFull.Visibility = detailed ? Visibility.Collapsed : Visibility.Visible;
        BoltCut.Visibility = detailed ? Visibility.Visible : Visibility.Collapsed;
        Pad.Visibility = detailed ? Visibility.Visible : Visibility.Collapsed;
        LegFilled.Visibility = detailed ? Visibility.Collapsed : Visibility.Visible;
        LegOutline.Visibility = detailed ? Visibility.Visible : Visibility.Collapsed;
        Dimension.Visibility = detailed ? Visibility.Visible : Visibility.Collapsed;
    }
}
