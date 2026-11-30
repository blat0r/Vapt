using System.Globalization;
using System.Xml.Linq;

namespace Vapt.Core.Tests;

/// <summary>
/// Lê os XAML de tema como XML (o projeto de testes só referencia o Vapt.Core)
/// e confere valores dos tokens, contraste e as sobrescritas do Fluent.
/// </summary>
public class DesignTokensTests
{
    private static readonly XNamespace X = "http://schemas.microsoft.com/winfx/2006/xaml";

    private static string RepoRoot()
    {
        var dir = new DirectoryInfo(AppContext.BaseDirectory);
        while (dir != null && !File.Exists(Path.Combine(dir.FullName, "Vapt.slnx"))) dir = dir.Parent;
        return dir?.FullName ?? throw new InvalidOperationException("Vapt.slnx não encontrado acima de " + AppContext.BaseDirectory);
    }

    private static XDocument Load(string file) =>
        XDocument.Load(Path.Combine(RepoRoot(), "src", "Vapt.App", "Themes", file));

    private static string? Key(XElement e) => (string?)e.Attribute(X + "Key");

    private static Dictionary<string, string> Colors()
    {
        var doc = Load("Tokens.xaml");
        return doc.Descendants()
            .Where(e => e.Name.LocalName == "Color" && Key(e) != null)
            .ToDictionary(e => Key(e)!, e => e.Value.Trim());
    }

    private static double Lum(string argb)
    {
        var h = argb.TrimStart('#');
        double Ch(int i)
        {
            var v = int.Parse(h.Substring(h.Length - 6 + i * 2, 2), NumberStyles.HexNumber) / 255.0;
            return v <= 0.03928 ? v / 12.92 : Math.Pow((v + 0.055) / 1.055, 2.4);
        }
        return 0.2126 * Ch(0) + 0.7152 * Ch(1) + 0.0722 * Ch(2);
    }

    private static double Contrast(string a, string b)
    {
        var (l1, l2) = (Lum(a), Lum(b));
        if (l1 < l2) (l1, l2) = (l2, l1);
        return (l1 + 0.05) / (l2 + 0.05);
    }

    [Fact]
    public void Tokens_have_the_spec_values()
    {
        var expected = new Dictionary<string, string>
        {
            ["VaptBgColor"] = "#FF15121C", ["VaptBg2Color"] = "#FF1B1723", ["VaptBg3Color"] = "#FF231E2D",
            ["VaptLineColor"] = "#FFD9D2EA", ["VaptLine2Color"] = "#FF7A7190", ["VaptLine3Color"] = "#FF342D40",
            ["VaptInkColor"] = "#FFF4F1FA", ["VaptMuteColor"] = "#FFB3ABC4", ["VaptFaintColor"] = "#FF938AA7",
            ["VaptAccentColor"] = "#FFB794FF", ["VaptBrandColor"] = "#FF6B3FD4", ["VaptBrandHiColor"] = "#FF9D7AF0",
            ["VaptHotColor"] = "#FFFFB25B", ["VaptOkColor"] = "#FF6EE7A8", ["VaptBadColor"] = "#FFFF7A8A",
        };
        var colors = Colors();
        var doc = Load("Tokens.xaml");
        var keys = doc.Descendants().Select(Key).Where(k => k != null).ToHashSet();
        foreach (var (k, v) in expected)
        {
            Assert.True(colors.ContainsKey(k), $"falta {k}");
            Assert.Equal(v, colors[k], ignoreCase: true);
            var brush = k.Replace("Color", "Brush");
            Assert.True(keys.Contains(brush), $"falta {brush}");
        }
        Assert.Contains("VaptCardCornerRadius", keys);
        Assert.Contains("VaptButtonCornerRadius", keys);
    }

    [Fact]
    public void Token_pairs_meet_contrast_minimums()
    {
        var c = Colors();
        var failures = new List<string>();
        void Check(string fg, string bg, double min)
        {
            var r = Contrast(c[$"Vapt{fg}Color"], c[$"Vapt{bg}Color"]);
            if (r < min) failures.Add($"{fg} em {bg}: {r:F2} < {min}");
        }
        foreach (var bg in new[] { "Bg", "Bg2", "Bg3" })
            foreach (var fg in new[] { "Ink", "Mute", "Faint", "Accent", "Hot" })
                Check(fg, bg, 4.5);
        foreach (var bg in new[] { "Bg", "Bg2" }) Check("Mute", bg, 7);
        var white = Contrast("#FFFFFFFF", c["VaptBrandColor"]);
        if (white < 5) failures.Add($"branco em Brand: {white:F2} < 5");
        Check("BrandHi", "Bg3", 3);
        Check("Line2", "Bg3", 3);
        Assert.True(failures.Count == 0, string.Join("; ", failures));
    }

    [Fact]
    public void High_contrast_is_left_to_the_system()
    {
        var doc = Load("FluentOverrides.xaml");
        var dicts = doc.Descendants().Where(e => e.Name.LocalName == "ResourceDictionary" && Key(e) != null).ToList();
        var hc = dicts.SingleOrDefault(e => Key(e) == "HighContrast");
        Assert.NotNull(hc);
        Assert.Empty(hc!.Elements());
        var dark = dicts.SingleOrDefault(e => Key(e) == "Dark");
        Assert.NotNull(dark);
        var have = dark!.Elements().Select(Key).ToHashSet();
        var required = new[]
        {
            "ApplicationPageBackgroundThemeBrush", "SolidBackgroundFillColorBaseBrush", "CardBackgroundFillColorDefaultBrush",
            "CardStrokeColorDefaultBrush", "TextFillColorPrimaryBrush", "TextFillColorSecondaryBrush", "TextFillColorTertiaryBrush",
            "AccentFillColorDefaultBrush", "AccentFillColorSecondaryBrush", "AccentFillColorTertiaryBrush", "AccentTextFillColorPrimaryBrush",
            "SystemAccentColor", "SystemAccentColorLight1", "SystemAccentColorLight2", "SystemAccentColorLight3",
            "SystemAccentColorDark1", "SystemAccentColorDark2", "SystemAccentColorDark3",
            "NavigationViewDefaultPaneBackground", "NavigationViewExpandedPaneBackground",
            "ControlFillColorDefaultBrush", "ControlStrokeColorDefaultBrush",
        };
        var missing = required.Where(k => !have.Contains(k)).ToList();
        Assert.True(missing.Count == 0, "faltam no Dark: " + string.Join(", ", missing));
    }

    [Fact]
    public void App_styles_use_theme_keys_not_fixed_brushes()
    {
        var doc = XDocument.Load(Path.Combine(RepoRoot(), "src", "Vapt.App", "App.xaml"));
        var styles = new[] { "CardBorderStyle", "SectionHeaderStyle" };
        foreach (var name in styles)
        {
            var style = doc.Descendants().SingleOrDefault(e => e.Name.LocalName == "Style" && Key(e) == name);
            Assert.NotNull(style);
            var fixedRefs = style!.Elements().Where(e => e.Name.LocalName == "Setter")
                .Select(e => (string?)e.Attribute("Value") ?? "")
                .Where(v => System.Text.RegularExpressions.Regex.IsMatch(v, @"Vapt\w*Brush"))
                .ToList();
            Assert.True(fixedRefs.Count == 0, $"{name} usa pincel fixo: {string.Join(", ", fixedRefs)}");
        }
    }

    [Fact]
    public void Accent_control_keys_exist_in_Dark_and_use_the_right_tokens()
    {
        var colors = Colors();
        var doc = Load("FluentOverrides.xaml");
        var dark = doc.Descendants().Single(e => e.Name.LocalName == "ResourceDictionary" && Key(e) == "Dark");
        var brushes = dark.Elements().Where(e => e.Name.LocalName == "SolidColorBrush" && Key(e) != null)
            .ToDictionary(e => Key(e)!, e => (string?)e.Attribute("Color") ?? "");

        // Resolve "{StaticResource VaptXColor}" ou cor literal para ARGB.
        string Argb(string v)
        {
            var m = System.Text.RegularExpressions.Regex.Match(v, @"StaticResource\s+(\w+)");
            return m.Success ? colors[m.Groups[1].Value] : v;
        }

        var brand = colors["VaptBrandColor"];
        var brandHi = colors["VaptBrandHiColor"];
        var accent = colors["VaptAccentColor"];
        const string white = "#FFFFFFFF";
        var expected = new Dictionary<string, string>
        {
            ["AccentButtonBackground"] = brand, ["AccentButtonForeground"] = white,
            ["AccentButtonBackgroundPointerOver"] = brand, ["AccentButtonBackgroundPressed"] = brand,
            ["AccentButtonForegroundPointerOver"] = white, ["AccentButtonForegroundPressed"] = white,
            ["ToggleSwitchFillOn"] = brandHi, ["ToggleSwitchStrokeOn"] = brandHi, ["ToggleSwitchKnobFillOn"] = white,
            ["CheckBoxCheckBackgroundFillChecked"] = brandHi, ["CheckBoxCheckBackgroundStrokeChecked"] = brandHi,
            ["CheckBoxCheckGlyphForegroundChecked"] = white,
            ["ToggleButtonBackgroundChecked"] = brand, ["ToggleButtonForegroundChecked"] = white,
            ["ProgressBarForeground"] = accent, ["ProgressRingForegroundThemeBrush"] = accent,
            ["NavigationViewSelectionIndicatorForeground"] = accent, ["SliderTrackValueFill"] = accent,
            ["SliderThumbBackground"] = accent,
        };
        var problems = new List<string>();
        foreach (var (key, want) in expected)
        {
            if (!brushes.TryGetValue(key, out var v)) problems.Add($"falta {key}");
            else if (!string.Equals(Argb(v), want, StringComparison.OrdinalIgnoreCase)) problems.Add($"{key} = {Argb(v)}, esperado {want}");
        }

        // Desabilitado continua legível: texto sobre o fundo desabilitado com pelo menos 4,5:1.
        var disabledFg = Argb(brushes["AccentButtonForegroundDisabled"]);
        var disabledBg = Argb(brushes["AccentButtonBackgroundDisabled"]);
        if (Contrast(disabledFg, disabledBg) < 4.5) problems.Add("botão de destaque desabilitado sem contraste");
        // Texto branco sobre o roxo da marca (botão de destaque, ToggleButton marcado).
        if (Contrast(white, brand) < 4.5) problems.Add("branco sobre a marca abaixo de 4,5:1");

        Assert.True(problems.Count == 0, string.Join("; ", problems));
    }

    [Fact]
    public void CheckBox_stays_a_square_with_radius_4()
    {
        var app = XDocument.Load(Path.Combine(RepoRoot(), "src", "Vapt.App", "App.xaml"));
        var style = app.Descendants().SingleOrDefault(e =>
            e.Name.LocalName == "Style" && Key(e) == null && (string?)e.Attribute("TargetType") == "CheckBox");
        Assert.NotNull(style);
        // Sem o BasedOn a caixa perde o modelo do Fluent.
        Assert.Contains("DefaultCheckBoxStyle", (string?)style!.Attribute("BasedOn"));
        var radius = style.Elements().Single(e => (string?)e.Attribute("Property") == "CornerRadius").Attribute("Value")!.Value;
        Assert.Equal("{StaticResource VaptCheckBoxCornerRadius}", radius);
        var token = Load("Tokens.xaml").Descendants().Single(e => Key(e) == "VaptCheckBoxCornerRadius");
        Assert.Equal("4", token.Value.Trim()); // a caixa tem 20 px: a partir de 9 ela vira círculo

        // Nenhuma página desfaz isso com raio próprio na caixa ou outro estilo de CheckBox.
        // Padrão: o atributo CornerRadius numa tag <CheckBox>, ou um estilo com TargetType="CheckBox".
        var src = Path.Combine(RepoRoot(), "src", "Vapt.App");
        foreach (var file in new[] { "Pages", "Controls" }.SelectMany(d => Directory.GetFiles(Path.Combine(src, d), "*.*", SearchOption.AllDirectories))
                     .Append(Path.Combine(src, "MainWindow.xaml")).Where(f => f.EndsWith(".xaml")))
        {
            var bad = XDocument.Load(file).Descendants().Any(e =>
                (e.Name.LocalName == "CheckBox" && e.Attribute("CornerRadius") != null)
                || (e.Name.LocalName == "Style" && (string?)e.Attribute("TargetType") == "CheckBox"));
            Assert.False(bad, $"{Path.GetFileName(file)} muda a forma do CheckBox");
        }
    }

    [Fact]
    public void InfoBar_uses_the_theme_font()
    {
        var app = XDocument.Load(Path.Combine(RepoRoot(), "src", "Vapt.App", "App.xaml"));
        var style = app.Descendants().SingleOrDefault(e =>
            e.Name.LocalName == "Style" && Key(e) == null && (string?)e.Attribute("TargetType") == "InfoBar");
        Assert.NotNull(style);
        var font = style!.Elements().Single(e => (string?)e.Attribute("Property") == "FontFamily");
        Assert.Equal("{StaticResource ContentControlThemeFontFamily}", (string?)font.Attribute("Value"));
    }
}
