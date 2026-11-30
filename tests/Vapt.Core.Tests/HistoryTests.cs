using Vapt.Core.Home;
using Vapt.Core.Perf;
using Vapt.Core.Tweaks;

namespace Vapt.Core.Tests;

public class HistoryTests : IDisposable
{
    private readonly string _dir = Directory.CreateTempSubdirectory("vapt-hist").FullName;

    private string File => Path.Combine(_dir, "v2", "history.json");

    public void Dispose() => Directory.Delete(_dir, true);

    private static HistoryItem Item(string id, bool ok = true, long freed = 0, string result = "Sensor ligado", params string[] tweaks) => new(id, "Título " + id, result, ok, tweaks, freed);

    [Fact]
    public void Newest_first_survives_reopen_and_is_capped()
    {
        var h = new History(File);
        Assert.Empty(h.Load());
        for (var i = 0; i < 55; i++)
        {
            h.Add(new HistoryEntry(new DateTime(2026, 11, 30, 0, 0, 0, DateTimeKind.Utc).AddMinutes(i), [Item(i.ToString())]));
        }

        var list = new History(File).Load();
        Assert.Equal(50, list.Count);
        Assert.Equal("54", list[0].Items[0].Id);
    }

    [Fact]
    public async Task Undo_marks_only_that_item()
    {
        var h = new History(File);
        var e = new HistoryEntry(DateTime.UtcNow, [Item("a", tweaks: "ajuste-que-nao-existe"), Item("b")]);
        h.Add(e);
        await h.UndoAsync(h.Load()[0], h.Load()[0].Items[0]);
        Assert.Equal([true, false], h.Load()[0].Items.Select(i => i.Undone));
    }

    [Fact]
    public void A_change_elsewhere_releases_old_entries()
    {
        var h = new History(File);
        var e = new HistoryEntry(DateTime.UtcNow, [Item("a", tweaks: ["t1", "t2"])]);
        h.Release("t1"); // sem arquivo: não cria
        Assert.False(System.IO.File.Exists(File));
        h.Add(e);
        h.Release("t1");
        Assert.Equal(["t2"], h.Load()[0].Items[0].Tweaks);
        h.Update(e with { Items = [.. e.Items, Item("b")] });
        Assert.Equal(2, Assert.Single(h.Load()).Items.Count);
    }

    [Fact]
    public void Consent_expires_and_state_round_trips()
    {
        var path = Path.Combine(_dir, "v2", "state.json");
        var now = DateTime.UtcNow;
        AppState.Change(s => s with { WelcomeDone = true, DriverConsentAt = now }, path);
        var s = AppState.Load(path);
        Assert.True(s.WelcomeDone && s.ConsentValid(now.AddMinutes(4)));
        Assert.False(s.ConsentValid(now.AddMinutes(6)));
        Assert.False(s.ConsentValid(now.AddMinutes(-1)));
        Assert.False(new AppState().ConsentValid(now));
    }

    [Fact]
    public void Account_policies_need_admin()
    {
        Assert.True(TweakCatalog.All.First(t => t.Id == "bing-search").NeedsAdmin);
        Assert.False(TweakCatalog.All.First(t => t.Id == "ads-id").NeedsAdmin);
    }

    [Fact]
    public void Damaged_or_odd_file_is_not_fatal()
    {
        Directory.CreateDirectory(Path.GetDirectoryName(File)!);
        System.IO.File.WriteAllText(File, "[{\"Items\":null},{\"Items\":[{\"Id\":null}]}]");
        Assert.Empty(new History(File).Load());
        System.IO.File.WriteAllText(File, "[{");
        var h = new History(File);
        Assert.Empty(h.Load());
        h.Add(new HistoryEntry(DateTime.UtcNow, [Item("a")]));
        Assert.Single(h.Load());
    }

    [Fact]
    public void Summary_says_what_happened()
    {
        Assert.Equal("Pronto. Liberou 1,5 GB. Sensor ligado.", History.Summary([Item("junk", freed: 1610612736, result: "1,5 GB liberados"), Item("s")]));
        Assert.Equal("Corrigi 1 de 2. Sensor ligado. Título x: o Windows bloqueou.", History.Summary([Item("s"), Item("x", ok: false, result: "o Windows bloqueou")]));
        Assert.Contains("administrador", History.Explain(new UnauthorizedAccessException()));
        Assert.Contains("em uso", History.Explain(new IOException()));
    }

    [Fact]
    public void Only_the_official_pawnio_runs()
    {
        Assert.False(SensorHub.IsOfficialPawnIo(new MemoryStream([1, 2, 3])));
        var root = AppContext.BaseDirectory;
        while (!System.IO.File.Exists(Path.Combine(root, "Vapt.slnx"))) root = Path.GetDirectoryName(root)!;
        using var setup = System.IO.File.OpenRead(Path.Combine(root, "assets", "PawnIO_setup.exe"));
        Assert.True(SensorHub.IsOfficialPawnIo(setup));
    }

    [Fact]
    public async Task Every_automatic_fix_says_what_it_does()
    {
        var report = await HealthCheck.RunAsync();
        Assert.All(report.Findings.Where(f => f.Fix is not null), f => Assert.False(string.IsNullOrEmpty(f.Promise)));
        Assert.All(report.Findings.SelectMany(f => f.Tweaks), id => Assert.Contains(TweakCatalog.All, t => t.Id == id));
    }
}
