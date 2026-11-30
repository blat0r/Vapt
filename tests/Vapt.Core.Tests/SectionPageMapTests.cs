using System.Runtime.CompilerServices;
using System.Text.RegularExpressions;
using Vapt.Core.Navigation;

namespace Vapt.Core.Tests;

/// <summary>Lê o código da SectionPage (os testes só enxergam o Core): toda seção e aba precisa ter página.</summary>
public class SectionPageMapTests
{
    static string Source([CallerFilePath] string here = "") =>
        File.ReadAllText(Path.Combine(Path.GetDirectoryName(here)!, "..", "..", "src", "Vapt.App", "Pages", "SectionPage.xaml.cs"));

    // A tabela literal da tarefa: etiqueta antiga -> página.
    static readonly (string Tag, string Page)[] Brief =
    [
        ("cleanup", "CleanupPage"), ("disk", "DiskPage"), ("duplicates", "DuplicatesPage"), ("tweaks", "TweaksPage"), ("turbo", "TurboPage"), ("memory", "MemoryPage"),
        ("startup", "StartupPage"), ("system", "SystemPage"), ("sensors", "SensorsPage"), ("bench", "BenchPage"),
        ("stress", "StressPage"), ("oc", "OverclockPage"), ("overlay", "OverlayPage"), ("network", "NetworkPage"),
        ("usb", "UsbPage"), ("repair", "RepairPage"), ("debloat", "DebloatPage"), ("apps", "AppsPage"),
        ("settings", "SettingsPage"), ("inicio", "HomePage"),
    ];

    static List<(string Tag, string Page)> Mapped() =>
        Regex.Matches(Source(), @"\(""(\w+)"", typeof\((\w+)\)").Select(m => (m.Groups[1].Value, m.Groups[2].Value)).ToList();

    [Fact]
    public void Each_tag_maps_to_the_page_of_the_brief() =>
        Assert.Equal(Brief.OrderBy(b => b.Tag), Mapped().OrderBy(b => b.Tag));

    [Fact]
    public void Every_section_and_tab_has_exactly_one_page()
    {
        var mapped = Mapped().Select(m => NavigationModel.Resolve(m.Tag)).ToList();
        var expected = NavigationModel.Sections
            .SelectMany(s => Enumerable.Range(0, Math.Max(1, s.Tabs.Count)).Select(i => new NavTarget(s.Tag, i))).ToList();

        Assert.Equal(expected.ToHashSet(), mapped.ToHashSet());
        Assert.Equal(expected.Count, mapped.Count);
    }

    [Theory]
    [InlineData("Início", "", "Início")]
    [InlineData("Rede", "Ferramentas", "Rede, Ferramentas")]
    public void Search_hit_reads_as_title_and_subtitle(string title, string subtitle, string spoken) =>
        Assert.Equal(spoken, new SearchHit(title, subtitle, "x").ToString());
}
