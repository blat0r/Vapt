using System.Text.RegularExpressions;
using Vapt.Core.Cleanup;
using Vapt.Core.Debloat;
using Vapt.Core.Navigation;
using Vapt.Core.Tweaks;

namespace Vapt.Core.Tests;

/// <summary>O que a interface promete tem que ser verdade.</summary>
public class PromiseTests
{
    [Theory]
    [InlineData("Microsoft.Windows.Photos")]
    [InlineData("Microsoft.WindowsCalculator")]
    [InlineData("Microsoft.WindowsStore")]
    [InlineData("Microsoft.GamingApp")]
    [InlineData("Microsoft.XboxGamingOverlay")]
    [InlineData("Microsoft.OutlookForWindows")]
    [InlineData("Microsoft.XboxApp")]
    [InlineData("Microsoft.Office.OneNote")]
    [InlineData("Microsoft.Office.Sway")]
    [InlineData("Microsoft.MicrosoftOfficeHub")]
    [InlineData("Microsoft.MicrosoftStickyNotes")]
    [InlineData("Microsoft.WindowsSoundRecorder")]
    [InlineData("Microsoft.MicrosoftJournal")]
    public void Recommended_cleanup_never_removes(string id) =>
        Assert.DoesNotContain(DebloatCatalog.Apps, a => a.Id == id && a.Recommended && a.Selected);

    [Fact]
    public void Risky_things_say_why_and_are_not_checked()
    {
        Assert.All(TweakCatalog.All.Where(t => t.Risk == TweakRisk.Moderate), t => Assert.False(string.IsNullOrEmpty(t.Warning), t.Id));
        Assert.All(CleanupCatalog.Build().Where(i => i.Warning is not null), i => Assert.False(i.DefaultOn, i.Id));
        Assert.Contains(CleanupCatalog.Build(), i => i.Id == "recycle" && i.Warning is not null);
    }

    [Fact]
    public void Titles_are_in_plain_words()
    {
        Assert.All(TweakCatalog.All, t => Assert.DoesNotMatch("(?i)telemetria|debloat|jitter|bufferbloat|fullscreen", t.Name));
        Assert.All(CleanupCatalog.Build(), i => Assert.DoesNotMatch("(?i)prefetch|telemetria", i.Name));
    }

    [Fact]
    public void Every_section_has_its_own_icon()
    {
        foreach (var s in NavigationModel.Sections.Where(s => s.Tag != "configuracoes"))
        {
            Assert.Matches(new Regex(@"^F1 [MLZ0-9.,\- ]+$"), NavIcons.For(s.Tag));
        }
    }
}
