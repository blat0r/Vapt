using System.Globalization;
using System.Text.Json;
using System.Text.RegularExpressions;
using System.Xml.Linq;

namespace Vapt.Core.Tests;

/// <summary>
/// O XamlControlsResources resolve os StaticResource de fábrica ao carregar: sobrescrever TextFillColorPrimaryBrush
/// não muda ButtonForeground. Este teste lê o generic.xaml do pacote e exige que cada chave de controle que aponta
/// para uma das nossas também esteja no dicionário Dark.
/// </summary>
public class FluentAliasTests
{
    private static readonly XNamespace X = "http://schemas.microsoft.com/winfx/2006/xaml";

    // Deixados de propósito: controles que o Vapt não usa. Ao usar um deles, tire daqui e refaça as chaves.
    private static readonly string[] Unused =
    [
        "AppBar", "CommandBar", // só no menu de contexto do campo de texto (texto branco de fábrica, legível)
        "InkToolbar", "MediaTransport", "ColorPicker", "PersonPicture", "RatingControl", "SwipeItem", "InfoBadge", "TeachingTip",
        "CalendarView", "CalendarDate", "DatePicker", "TimePicker", "DateTimePicker", "LoopingSelector",
        "TabView", "TreeView", "GridView", "FlipView", "ListBox", "Pivot", "PipsPager", "PagerControl", "MenuBar",
        "SplitButton", "SplitMenu", "RadioButtons",
        "TopNavigation", // menu no topo: o nosso é só lateral
        "ButtonReveal",  // efeito do Windows 10, sem uso
    ];

    private static string Root()
    {
        var dir = new DirectoryInfo(AppContext.BaseDirectory);
        while (dir != null && !File.Exists(Path.Combine(dir.FullName, "Vapt.slnx"))) dir = dir.Parent;
        return dir?.FullName ?? throw new InvalidOperationException("Vapt.slnx não encontrado.");
    }

    private static string? Key(XElement e) => (string?)e.Attribute(X + "Key");

    private static Dictionary<string, XElement> Dark() =>
        XDocument.Load(Path.Combine(Root(), "src", "Vapt.App", "Themes", "FluentOverrides.xaml")).Descendants()
            .Single(e => e.Name.LocalName == "ResourceDictionary" && Key(e) == "Dark")
            .Elements().ToDictionary(e => Key(e)!);

    /// <summary>generic.xaml restaurado para o app (a versão sai do project.assets.json); nulo se não há pacote.</summary>
    private static string? GenericXaml()
    {
        var assets = Path.Combine(Root(), "src", "Vapt.App", "obj", "project.assets.json");
        if (!File.Exists(assets)) return null;
        using var json = JsonDocument.Parse(File.ReadAllText(assets));
        var lib = json.RootElement.GetProperty("libraries").EnumerateObject()
            .Select(p => p.Name).FirstOrDefault(n => n.StartsWith("Microsoft.WindowsAppSDK.WinUI/", StringComparison.OrdinalIgnoreCase));
        if (lib is null) return null;
        return json.RootElement.GetProperty("packageFolders").EnumerateObject()
            .Select(f => Path.Combine(f.Name, lib.ToLowerInvariant().Replace('/', Path.DirectorySeparatorChar), "lib", "native", "Microsoft.UI", "Themes", "generic.xaml"))
            .FirstOrDefault(File.Exists);
    }

    /// <summary>Pulado (e não aprovado) quando o app não foi restaurado nesta máquina.</summary>
    private sealed class PackageFactAttribute : FactAttribute
    {
        public PackageFactAttribute()
        {
            // No CI o pacote tem de estar restaurado: pular ali esconderia a falha.
            if (GenericXaml() is null && Environment.GetEnvironmentVariable("GITHUB_ACTIONS") is null) Skip = "generic.xaml do WinUI ausente: restaure o Vapt.App.";
        }
    }

    [PackageFact]
    public void Every_control_key_that_aliases_an_overridden_key_is_overridden_too()
    {
        Assert.True(GenericXaml() is not null, "generic.xaml do WinUI ausente: restaure o Vapt.App.");
        var theme = XDocument.Load(GenericXaml()!).Root!.Elements().Single(e => e.Name.LocalName == "ResourceDictionary.ThemeDictionaries")
            .Elements().Single(e => Key(e) == "Default");
        var alias = theme.Elements().Where(e => e.Name.LocalName == "StaticResource" && Key(e) != null)
            .GroupBy(e => Key(e)!).ToDictionary(g => g.Key, g => (string)g.Last().Attribute("ResourceKey")!);
        Assert.True(alias.Count > 1000, $"só {alias.Count} apelidos lidos: o formato do generic.xaml mudou");

        var dark = Dark();
        var missing = new List<string>();
        foreach (var key in alias.Keys)
        {
            if (dark.ContainsKey(key) || Unused.Any(u => key.StartsWith(u, StringComparison.Ordinal))) continue;
            var seen = new HashSet<string>();
            for (var k = key; alias.TryGetValue(k, out var next) && seen.Add(k); k = next)
                if (dark.ContainsKey(next)) { missing.Add($"{key} -> {next}"); break; }
        }
        Assert.True(missing.Count == 0, $"{missing.Count} chaves ainda com a cor de fábrica: " + string.Join(", ", missing));

        // Cada prefixo liberado precisa existir: um que sobrou de outra versão esconde erro futuro.
        var dead = Unused.Where(u => !alias.Keys.Any(k => k.StartsWith(u, StringComparison.Ordinal))).ToList();
        Assert.True(dead.Count == 0, "prefixos sem chave nenhuma: " + string.Join(", ", dead));
    }

    // ── Contraste ────────────────────────────────────────────────────────

    private static double[] Rgb(string hex) =>
        Enumerable.Range(0, 3).Select(i => (double)int.Parse(hex.AsSpan(hex.Length - 6 + i * 2, 2), NumberStyles.HexNumber)).ToArray();

    private static double Lum(double[] c)
    {
        var l = c.Select(v => v / 255).Select(v => v <= 0.03928 ? v / 12.92 : Math.Pow((v + 0.055) / 1.055, 2.4)).ToArray();
        return 0.2126 * l[0] + 0.7152 * l[1] + 0.0722 * l[2];
    }

    private static double Contrast(double[] a, double[] b)
    {
        var (x, y) = (Lum(a), Lum(b));
        return (Math.Max(x, y) + 0.05) / (Math.Min(x, y) + 0.05);
    }

    private static Dictionary<string, string> Tokens() =>
        XDocument.Load(Path.Combine(Root(), "src", "Vapt.App", "Themes", "Tokens.xaml")).Descendants()
            .Where(e => e.Name.LocalName == "Color").ToDictionary(e => Key(e)!, e => e.Value.Trim());

    /// <summary>Cor do pincel composta sobre o fundo (a opacidade conta).</summary>
    private static double[] Over(XElement brush, double[] under, Dictionary<string, string> tokens)
    {
        var color = (string)brush.Attribute("Color")!;
        var m = Regex.Match(color, @"StaticResource\s+(\w+)");
        var top = Rgb(m.Success ? tokens[m.Groups[1].Value] : color);
        var alpha = double.Parse((string?)brush.Attribute("Opacity") ?? "1", CultureInfo.InvariantCulture);
        return top.Select((v, i) => v * alpha + under[i] * (1 - alpha)).ToArray();
    }

    [Theory]
    [InlineData("ButtonForeground", "ButtonBackground")]
    [InlineData("ButtonForegroundPointerOver", "ButtonBackgroundPointerOver")]
    [InlineData("ButtonForegroundPressed", "ButtonBackgroundPressed")]
    [InlineData("ButtonForegroundDisabled", "ButtonBackgroundDisabled")]
    [InlineData("ToggleButtonForegroundDisabled", "ToggleButtonBackgroundDisabled")]
    [InlineData("ComboBoxForeground", "ComboBoxBackground")]
    [InlineData("ComboBoxForegroundDisabled", "ComboBoxBackgroundDisabled")]
    [InlineData("TextControlForeground", "TextControlBackground")]
    [InlineData("TextControlForegroundFocused", "TextControlBackgroundFocused")]
    [InlineData("TextControlForegroundDisabled", "TextControlBackgroundDisabled")]
    [InlineData("TextControlPlaceholderForeground", "TextControlBackground")]
    [InlineData("TextControlPlaceholderForegroundDisabled", "TextControlBackgroundDisabled")]
    [InlineData("ExpanderHeaderForeground", "ExpanderHeaderBackground")]
    [InlineData("ExpanderHeaderDisabledForeground", "ExpanderHeaderBackground")]
    [InlineData("ExpanderForeground", "ExpanderContentBackground")]
    [InlineData("CheckBoxForegroundUncheckedDisabled", "ExpanderContentBackground")]
    [InlineData("RadioButtonForegroundDisabled", "ExpanderContentBackground")]
    [InlineData("ContentDialogForeground", "ContentDialogBackground")]
    [InlineData("ContentDialogForeground", "ContentDialogTopOverlay")]
    [InlineData("InfoBarTitleForeground", "InfoBarErrorSeverityBackgroundBrush")]
    [InlineData("InfoBarTitleForeground", "InfoBarWarningSeverityBackgroundBrush")]
    [InlineData("InfoBarMessageForeground", "InfoBarSuccessSeverityBackgroundBrush")]
    [InlineData("InfoBarMessageForeground", "InfoBarInformationalSeverityBackgroundBrush")]
    [InlineData("InfoBarHyperlinkButtonForeground", "InfoBarWarningSeverityBackgroundBrush")]
    [InlineData("InfoBarErrorSeverityIconForeground", "InfoBarErrorSeverityIconBackground")]
    [InlineData("InfoBarWarningSeverityIconForeground", "InfoBarWarningSeverityIconBackground")]
    [InlineData("InfoBarSuccessSeverityIconForeground", "InfoBarSuccessSeverityIconBackground")]
    [InlineData("InfoBarInformationalSeverityIconForeground", "InfoBarInformationalSeverityIconBackground")]
    [InlineData("HyperlinkButtonForegroundPressed", "ExpanderContentBackground")]
    [InlineData("ListViewItemForegroundSelected", "ListViewItemBackgroundSelected")]
    [InlineData("NavigationViewItemForeground", "NavigationViewExpandedPaneBackground")]
    [InlineData("SelectorBarItemForeground", "ApplicationPageBackgroundThemeBrush")]
    [InlineData("MenuFlyoutItemForegroundDisabled", "ExpanderContentBackground")]
    public void Text_pairs_reach_4_5(string fg, string bg)
    {
        var (dark, tokens) = (Dark(), Tokens());
        foreach (var page in new[] { "VaptBgColor", "VaptBg2Color", "VaptBg3Color" })
        {
            var under = Over(dark[bg], Rgb(tokens[page]), tokens);
            var r = Contrast(Over(dark[fg], under, tokens), under);
            Assert.True(r >= 4.5, $"{fg} em {bg} (sobre {page}): {r:F2}");
        }
    }

    [Fact]
    public void Selected_text_is_readable()
    {
        var (dark, tokens) = (Dark(), Tokens());
        // O texto selecionado é branco; o fundo da seleção vem desta chave.
        var brush = dark["TextControlSelectionHighlightColor"];
        Assert.Equal("{StaticResource VaptBrandColor}", (string?)brush.Attribute("Color"));
        Assert.True(Contrast(Rgb("FFFFFF"), Over(brush, Rgb(tokens["VaptBgColor"]), tokens)) >= 4.5);
    }

    // Marca branca sobre a caixa: gráfico, 3:1.
    [Theory]
    [InlineData("CheckBoxCheckGlyphForegroundIndeterminate", "CheckBoxCheckBackgroundFillIndeterminate")]
    [InlineData("RadioButtonCheckGlyphFill", "RadioButtonOuterEllipseCheckedFill")]
    public void Glyph_pairs_reach_3(string fg, string bg)
    {
        var (dark, tokens) = (Dark(), Tokens());
        var under = Over(dark[bg], Rgb(tokens["VaptBg2Color"]), tokens);
        Assert.True(Contrast(Over(dark[fg], under, tokens), under) >= 3);
    }
}
