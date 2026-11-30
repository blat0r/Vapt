using Vapt.Core.Navigation;

namespace Vapt.Core.Tests;

public class PanePolicyTests
{
    [Theory]
    [InlineData(800, false)]
    [InlineData(1099, false)]
    [InlineData(1100, true)]
    [InlineData(1180, true)]
    public void First_size_decides(double width, bool open) => Assert.Equal(open, new PanePolicy().Resize(width));

    [Fact]
    public void Only_crossing_the_limit_changes_it()
    {
        var p = new PanePolicy();
        Assert.True(p.Resize(1180));
        Assert.Null(p.Resize(1150));
        Assert.False(p.Resize(900));
        Assert.Null(p.Resize(800));
        Assert.True(p.Resize(1200));
    }

    [Fact]
    public void Manual_toggle_wins_until_the_app_closes()
    {
        var p = new PanePolicy();
        p.Resize(1180);
        Assert.True(p.Wanted);
        p.UserToggled();
        Assert.Null(p.Wanted);
        Assert.Null(p.Resize(800));
        Assert.Null(p.Resize(1300));
    }

    [Fact]
    public void Empty_size_is_ignored()
    {
        var p = new PanePolicy();
        Assert.Null(p.Resize(0));
        Assert.Null(p.Wanted);
        Assert.False(p.Resize(800));
    }
}
