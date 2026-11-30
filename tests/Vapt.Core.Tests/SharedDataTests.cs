using System.Security.AccessControl;
using System.Text.Json;
using System.Text.Json.Nodes;
using Vapt.Core.Debloat;
using Vapt.Core.Tweaks;
using Vapt.Core.Data;

namespace Vapt.Core.Tests;

public class SharedDataTests
{
    private sealed record Sample(string Name, int Count);

    private static string NewDir() =>
        Path.Combine(Path.GetTempPath(), "vapt-tests", Guid.NewGuid().ToString("N"));

    [Fact]
    public void Write_then_read_roundtrips()
    {
        var path = Path.Combine(NewDir(), "data.json");
        SharedData.Write(path, new Sample("a", 1));

        var r = SharedData.Read<Sample>(path);

        Assert.Equal(new Sample("a", 1), r.Value);
        Assert.False(r.Corrupt);
    }

    [Fact]
    public void Write_keeps_previous_version_as_bak()
    {
        var path = Path.Combine(NewDir(), "data.json");
        SharedData.Write(path, new Sample("v1", 1));
        SharedData.Write(path, new Sample("v2", 2));

        Assert.True(File.Exists(path + ".bak"));
        Assert.Equal(new Sample("v1", 1), JsonSerializer.Deserialize<Sample>(File.ReadAllText(path + ".bak")));
        Assert.Equal(new Sample("v2", 2), SharedData.Read<Sample>(path).Value);
    }

    [Fact]
    public void Missing_file_is_not_corrupt()
    {
        var r = SharedData.Read<Sample>(Path.Combine(NewDir(), "missing.json"));

        Assert.Null(r.Value);
        Assert.False(r.Corrupt);
        Assert.Null(r.QuarantinedTo);
    }

    [Fact]
    public void Corrupt_file_is_quarantined_not_deleted()
    {
        var dir = NewDir();
        Directory.CreateDirectory(dir);
        var path = Path.Combine(dir, "data.json");
        const string truncated = "{\"Name\":\"a\",\"Cou";
        File.WriteAllText(path, truncated);

        var r = SharedData.Read<Sample>(path);

        Assert.True(r.Corrupt);
        Assert.False(File.Exists(path));
        Assert.NotNull(r.QuarantinedTo);
        Assert.Matches(@"^data\.corrupt-\d{8}-\d{6}\.json$", Path.GetFileName(r.QuarantinedTo!));
        Assert.Equal(truncated, File.ReadAllText(r.QuarantinedTo!));
    }

    [Fact]
    public void Lock_is_exclusive_between_threads()
    {
        var held = new ManualResetEventSlim();
        var release = new ManualResetEventSlim();
        var a = new Thread(() =>
        {
            using (SharedData.Lock())
            {
                held.Set();
                release.Wait();
            }
        });
        a.Start();
        Assert.True(held.Wait(TimeSpan.FromSeconds(5)));

        Exception? fromB = null;
        var b = new Thread(() =>
        {
            try { SharedData.Lock(TimeSpan.FromMilliseconds(200)).Dispose(); }
            catch (Exception ex) { fromB = ex; }
        });
        b.Start();
        b.Join();
        Assert.IsType<TimeoutException>(fromB);

        release.Set();
        a.Join();

        Exception? afterRelease = null;
        var c = new Thread(() =>
        {
            try { SharedData.Lock(TimeSpan.FromSeconds(2)).Dispose(); }
            catch (Exception ex) { afterRelease = ex; }
        });
        c.Start();
        c.Join();
        Assert.Null(afterRelease);
    }

    [Fact]
    public void Lock_mutex_grants_current_user()
    {
        using (SharedData.Lock())
        {
            using var opened = MutexAcl.OpenExisting(SharedData.MutexName,
                System.Security.AccessControl.MutexRights.ReadPermissions);
            var sid = System.Security.Principal.WindowsIdentity.GetCurrent().User!;
            var rules = opened.GetAccessControl().GetAccessRules(true, false, typeof(System.Security.Principal.SecurityIdentifier));
            Assert.Contains(rules.Cast<System.Security.AccessControl.MutexAccessRule>(),
                r => r.IdentityReference.Equals(sid)
                     && r.AccessControlType == System.Security.AccessControl.AccessControlType.Allow
                     && (r.MutexRights & System.Security.AccessControl.MutexRights.FullControl) == System.Security.AccessControl.MutexRights.FullControl);
        }
    }

    [Fact]
    public void Abandoned_lock_is_recovered()
    {
        // Mantém a trava vazada referenciada, para o mutex não ser coletado antes do abandono ser observado.
        IDisposable? leaked = null;
        var t = new Thread(() => { leaked = SharedData.Lock(); });
        t.Start();
        t.Join();

        using (SharedData.Lock(TimeSpan.FromSeconds(2)))
        {
        }

        GC.KeepAlive(leaked);
    }

    [Fact]
    public void Unreadable_file_throws_instead_of_empty()
    {
        var dir = NewDir();
        var path = Path.Combine(dir, "data.json");
        SharedData.Write(path, new List<Sample> { new("a", 1) });

        using var hold = new FileStream(path, FileMode.Open, FileAccess.ReadWrite, FileShare.None);

        Assert.ThrowsAny<IOException>(() => SharedData.Read<Sample>(path));
        Assert.ThrowsAny<IOException>(() => SharedData.ReadList<Sample>(path));
    }

    [Fact]
    public void Quarantine_does_not_overwrite_earlier_evidence()
    {
        var dir = NewDir();
        Directory.CreateDirectory(dir);
        var path = Path.Combine(dir, "data.json");
        var moved = new HashSet<string>();
        for (var i = 0; i < 3; i++)
        {
            File.WriteAllText(path, "{\"x\":" + i + ",");
            moved.Add(SharedData.Read<Sample>(path).QuarantinedTo!);
        }

        Assert.Equal(3, moved.Count);
        Assert.Equal(3, Directory.GetFiles(dir, "*.corrupt-*.json").Length);
    }

    [Fact]
    public void Settings_keep_unknown_fields()
    {
        var dir = NewDir();
        Directory.CreateDirectory(dir);
        var path = Path.Combine(dir, "settings.json");
        File.WriteAllText(path, "{\"AutoUpdate\":false,\"v2\":{\"Animacoes\":\"reduzidas\"},\"Novo\":true}");

        Settings.Load(path).Save(path);

        var node = JsonNode.Parse(File.ReadAllText(path))!;
        Assert.Equal("reduzidas", (string?)node["v2"]!["Animacoes"]);
        Assert.True((bool)node["Novo"]!);
        Assert.False((bool)node["AutoUpdate"]!);
        Assert.Equal(1, (int)node["SchemaVersion"]!);
    }

    [Fact]
    public void Settings_unreadable_never_overwritten()
    {
        var dir = NewDir();
        Directory.CreateDirectory(dir);
        var path = Path.Combine(dir, "settings.json");
        const string original = "{\"AutoUpdate\":false,\"v2\":{\"k\":1}}";
        File.WriteAllText(path, original);

        Settings settings;
        using (new FileStream(path, FileMode.Open, FileAccess.ReadWrite, FileShare.None))
        {
            settings = Settings.Load(path);
        }

        settings.Save(path);

        Assert.Equal(original, File.ReadAllText(path));
    }

    [Fact]
    public void Journal_keeps_unknown_fields_top_and_nested()
    {
        var dir = NewDir();
        Directory.CreateDirectory(dir);
        var path = Path.Combine(dir, "backup.json");
        File.WriteAllText(path, "{\"Registry\":{\"HKCU\\\\X\\\\Y\":{\"Kind\":\"DWord\",\"Data\":\"-1\",\"Note\":\"v2\"}},\"Services\":{},\"Applied\":[\"ads-start\"],\"v2\":{\"k\":1}}");

        TweakJournal.Save(path, TweakJournal.Load(path, out _));

        var node = JsonNode.Parse(File.ReadAllText(path))!;
        const string key = "HKCU\\X\\Y";
        Assert.Equal(1, (int)node["v2"]!["k"]!);
        Assert.Equal("v2", (string?)node["Registry"]![key]!["Note"]);
        Assert.Equal("-1", (string?)node["Registry"]![key]!["Data"]);
        Assert.Equal("ads-start", (string?)node["Applied"]![0]);
    }

    [Fact]
    public void Corrupt_journal_is_quarantined_and_reported()
    {
        var dir = NewDir();
        Directory.CreateDirectory(dir);
        var path = Path.Combine(dir, "backup.json");
        File.WriteAllText(path, "{\"Registry\":{");

        var journal = TweakJournal.Load(path, out var corrupt);

        Assert.True(corrupt);
        Assert.False(File.Exists(path));
        Assert.Single(Directory.GetFiles(dir, "*.corrupt-*.json"));
        Assert.Empty(journal.Registry);
        Assert.Empty(journal.Applied);
    }

    [Fact]
    public void List_items_keep_unknown_fields()
    {
        var dir = NewDir();
        Directory.CreateDirectory(dir);
        var path = Path.Combine(dir, "removed-apps.json");
        File.WriteAllText(path, "[{\"Id\":\"a\",\"Name\":\"A\",\"When\":\"2026-11-29T10:00:00\",\"v2\":1}]");

        var list = SharedData.ReadList<DebloatEngine.RemovedApp>(path);
        SharedData.Write(path, list);

        var node = JsonNode.Parse(File.ReadAllText(path))!;
        Assert.Equal(1, (int)node[0]!["v2"]!);
    }

    [Fact]
    public void Journal_block_persists_across_loads()
    {
        var dir = NewDir();
        Directory.CreateDirectory(dir);
        var path = Path.Combine(dir, "backup.json");
        File.WriteAllText(path, "{\"Registry\":{");

        TweakJournal.Load(path, out var c);
        TweakJournal.Load(path, out var again);

        Assert.True(c);
        Assert.False(again);
        Assert.True(TweakJournal.IsBlocked(dir));
    }

    [Fact]
    public void Journal_block_clears_when_quarantine_file_removed()
    {
        var dir = NewDir();
        Directory.CreateDirectory(dir);
        var path = Path.Combine(dir, "backup.json");
        File.WriteAllText(path, "{\"Registry\":{");
        TweakJournal.Load(path, out _);
        Assert.True(TweakJournal.IsBlocked(dir));

        foreach (var f in Directory.GetFiles(dir, "backup.corrupt-*.json"))
        {
            File.Delete(f);
        }

        Assert.False(TweakJournal.IsBlocked(dir));
    }
    [Fact]
    public void Unblock_renames_markers_and_clears_block()
    {
        var dir = NewDir();
        Directory.CreateDirectory(dir);
        File.WriteAllText(Path.Combine(dir, "backup.corrupt-20260101-101010.json"), "um");
        File.WriteAllText(Path.Combine(dir, "backup.corrupt-20260101-101010-1.json"), "dois");
        Assert.True(TweakJournal.IsBlocked(dir));

        TweakJournal.Unblock(dir);

        Assert.False(TweakJournal.IsBlocked(dir));
        Assert.Equal("um", File.ReadAllText(Path.Combine(dir, "backup.corrupt-20260101-101010.json.conferido")));
        Assert.Equal("dois", File.ReadAllText(Path.Combine(dir, "backup.corrupt-20260101-101010-1.json.conferido")));
    }

    [Fact]
    public void LoadForChange_throws_on_corrupt_and_keeps_file_when_quarantine_fails()
    {
        var dir = NewDir();
        Directory.CreateDirectory(dir);
        var path = Path.Combine(dir, "backup.json");
        File.WriteAllText(path, "{\"Registry\":{");

        // Segura o arquivo sem FileShare.Delete: a leitura funciona, mas o Move da quarentena falha.
        using (new FileStream(path, FileMode.Open, FileAccess.Read, FileShare.ReadWrite))
        {
            Assert.Throws<JournalBlockedException>(() => TweakJournal.LoadForChange(path));
        }

        Assert.True(File.Exists(path));
        Assert.Equal("{\"Registry\":{", File.ReadAllText(path));
        Assert.Empty(Directory.GetFiles(dir, "*.corrupt-*.json"));
    }

    [Fact]
    public void LoadForChange_throws_when_already_blocked()
    {
        var dir = NewDir();
        Directory.CreateDirectory(dir);
        File.WriteAllText(Path.Combine(dir, "backup.corrupt-20260101-101010.json"), "x");

        Assert.Throws<JournalBlockedException>(() => TweakJournal.LoadForChange(Path.Combine(dir, "backup.json")));
    }

    [Fact]
    public void Read_recovers_from_bak_when_main_missing()
    {
        var path = Path.Combine(NewDir(), "data.json");
        SharedData.Write(path, new Sample("v1", 1));
        SharedData.Write(path, new Sample("v2", 2));
        File.Delete(path);

        var r = SharedData.Read<Sample>(path);

        Assert.Equal(new Sample("v1", 1), r.Value);
        Assert.True(File.Exists(path));
    }

    [Fact]
    public void Light_theme_setting_from_1x_survives_save()
    {
        var dir = NewDir();
        Directory.CreateDirectory(dir);
        var path = Path.Combine(dir, "settings.json");
        File.WriteAllText(path, "{\"Theme\":\"Light\",\"AutoUpdate\":true}");

        Settings.Load(path).Save(path);

        var node = JsonNode.Parse(File.ReadAllText(path))!;
        Assert.Equal("Light", (string?)node["Theme"]);
    }
}
