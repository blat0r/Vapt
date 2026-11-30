using System.Globalization;
using System.Text.RegularExpressions;
using Vapt.Core.Drawing;
using Vapt.Core.Hardware;
using Vapt.Core.Home;
using Vapt.Core.Navigation;
using Vapt.Core.Perf;

namespace Vapt.Core.Tests;

public class InventoryRulesTests
{
    private static Inventory Pc(string name) => InventoryRules.Build(DemoPcs.All[name], null);

    [Theory]
    [InlineData("amd", MachineKind.Desktop, "Ryzen 5 5600G", "Radeon Graphics", 1, 2)]
    [InlineData("intel", MachineKind.Desktop, "i7-13700K", "UHD Graphics 770", 2, 4)]
    [InlineData("gamer", MachineKind.Laptop, "i5-12450H", "UHD Graphics", 1, 1)]
    [InlineData("simples", MachineKind.Laptop, "Ryzen 5 7520U", "Radeon 610M", 0, 1)]
    [InlineData("mini", MachineKind.Compact, "N100", "UHD Graphics", 0, 1)]
    [InlineData("vm", MachineKind.Virtual, "5600G", null, 0, 1)]
    [InlineData("arm", MachineKind.Soc, "Snapdragon X Elite", "Adreno", 0, 1)]
    [InlineData("nobreak", MachineKind.Desktop, "Ryzen 7 5700X", null, 1, 1)]
    public void Builds_each_kind_of_pc(string pc, MachineKind kind, string cpu, string? igpu, int gpus, int drives)
    {
        var i = Pc(pc);
        Assert.Equal(kind, i.Kind);
        Assert.Contains(cpu, i.Cpus[0].Name);
        Assert.DoesNotContain("(", i.Cpus[0].Name);
        Assert.Equal(gpus, i.Gpus.Count);
        Assert.Equal(drives, i.Drives.Count);
        if (igpu is null) Assert.Null(i.Cpus[0].IntegratedGpu);
        else Assert.Contains(igpu, i.Cpus[0].IntegratedGpu);
    }

    [Theory]
    [InlineData("AMD Radeon(TM) Graphics", true)]
    [InlineData("AMD Radeon(TM) Vega 8 Graphics", true)]
    [InlineData("AMD Radeon(TM) RX Vega 11 Graphics", true)]
    [InlineData("AMD Radeon 780M Graphics", true)]
    [InlineData("AMD Radeon(TM) R7 Graphics", true)]
    [InlineData("AMD Radeon RX 6600", false)]
    [InlineData("AMD Radeon RX 7900 XTX", false)]
    [InlineData("AMD Radeon RX 6600M", false)]
    [InlineData("AMD Radeon RX Vega 64", false)]
    [InlineData("Radeon RX 580 Series", false)]
    public void Amd_integrated_by_name(string name, bool integrated) =>
        Assert.Equal(integrated, InventoryRules.IsIntegrated(new RawGpu(name, 0x1002, 5, 0, 1L << 30)));

    [Fact]
    public void Intel_arc_is_a_card_and_bus_zero_is_not()
    {
        Assert.False(InventoryRules.IsIntegrated(new RawGpu("Intel(R) Arc(TM) A750", 0x8086, 3, 0, 8L << 30)));
        Assert.True(InventoryRules.IsIntegrated(new RawGpu("Intel(R) Arc(TM) Graphics", 0x8086, 0, 2, 128 << 20)));
        Assert.True(InventoryRules.IsIntegrated(new RawGpu("Qualquer", 0x10DE, 4, 0, 0)));
    }

    [Fact]
    public void Fans_come_from_the_driver_or_the_power()
    {
        Assert.Equal([3, 1], Pc("intel").Gpus.Select(g => g.FansDrawn));
        Assert.Equal(2, Pc("nobreak").Gpus[0].FansDrawn); // 132 W
        Assert.Equal(0, Pc("gamer").Gpus[0].FansDrawn);
        var raw = DemoPcs.All["nobreak"];
        Assert.Equal(2, InventoryRules.Build(raw with { Gpus = [raw.Gpus![0] with { Watts = null }] }, null).Gpus[0].FansDrawn);
        Assert.Equal(1, InventoryRules.Build(raw with { Gpus = [raw.Gpus![0] with { Watts = 75 }] }, null).Gpus[0].FansDrawn);
        Assert.Equal(3, InventoryRules.Build(raw with { Gpus = [raw.Gpus![0] with { Watts = 450 }] }, null).Gpus[0].FansDrawn);
    }

    [Fact]
    public void Memory_slots_and_soldered()
    {
        var amd = Pc("amd").Ram;
        Assert.Equal(4, amd.Slots);
        Assert.Equal([1, 3], amd.Sticks.Select(s => s.Slot!.Value));
        var simples = Pc("simples").Ram;
        Assert.True(simples.Soldered);
        Assert.Empty(simples.Sticks);
        Assert.Null(simples.Slots);
        Assert.Equal(8L << 30, simples.Bytes);
        Assert.False(Pc("gamer").Ram.Soldered);
        Assert.Equal([0, 1], Pc("nobreak").Ram.Sticks.Select(s => s.Slot!.Value));
        // Mais pentes que encaixes declarados: não dá para confiar no número.
        var raw = DemoPcs.All["intel"];
        Assert.Null(InventoryRules.Build(raw with { Memory = raw.Memory! with { Slots = 2 } }, null).Ram.Slots);
    }

    [Fact]
    public void Ups_is_listed_and_usb_is_not_drawn()
    {
        var i = Pc("nobreak");
        Assert.Null(i.Battery);
        Assert.Contains("Nobreak", i.Listed);
        Assert.Contains("Pendrive (E:)", i.Listed);
        Assert.NotNull(Pc("arm").Battery);
        Assert.Equal(92, PartTexts.BatteryHealth(Pc("gamer").Battery));
        Assert.Null(PartTexts.BatteryHealth(new BatteryPart("battery", null, 5000, null)));
        Assert.Equal(100, PartTexts.BatteryHealth(new BatteryPart("battery", 5000, 5200, null)));
    }

    [Fact]
    public void Raid_without_type_never_becomes_a_cable_drive()
    {
        var d = Pc("mini").Drives.Single();
        Assert.Equal(DriveKind.SsdUnknown, d.Kind);
        Assert.True(d.Inside);
        Assert.Equal(["C:", "D:"], d.Letters);
    }

    [Fact]
    public void A_failed_query_keeps_the_part_and_says_so()
    {
        var before = Pc("intel");
        var after = InventoryRules.Build(DemoPcs.All["intel"] with { Disks = null, Gpus = null }, before);
        Assert.Equal(before.Drives, after.Drives);
        Assert.Equal(before.Gpus, after.Gpus);
        Assert.Equal(before.Cpus[0].IntegratedGpu, after.Cpus[0].IntegratedGpu);
        Assert.Equal(["as placas de vídeo", "os discos"], after.Missing);
        Assert.True(after.SameAs(before));
        var nothing = InventoryRules.Build(new RawHardware(null, null, null, null, null, null), null);
        Assert.Equal(5, nothing.Missing.Count);
        Assert.NotEmpty(nothing.Cpus);
    }

    [Fact]
    public void Twin_gpus_stay_apart()
    {
        var raw = DemoPcs.All["intel"];
        var g = raw.Gpus![1];
        var i = InventoryRules.Build(raw with { Gpus = [g, g with { Bus = 9 }] }, null);
        Assert.Equal(2, i.Gpus.Select(x => x.Bus).Distinct().Count());
        NvidiaGpu N(int bus, uint temp) => new(0, "x", temp, 0, 0, 0, 0, 0, 0, 0, 0, 0, 0, 0, 0, 0, "", 0) { Bus = bus, Device = 0 };
        Assert.Equal(50u, HomeSensors.Match(i.Gpus[0], i, [N(9, 70), N(1, 50)])!.TempC);
        Assert.Equal(70u, HomeSensors.Match(i.Gpus[1], i, [N(9, 70), N(1, 50)])!.TempC);
        Assert.Null(HomeSensors.Match(i.Gpus[0], i, [N(-1, 70), N(-1, 50)]));
    }
}

public class InventoryServiceTests : IDisposable
{
    private readonly string _dir = Directory.CreateTempSubdirectory("vapt-inv").FullName;

    private string File => Path.Combine(_dir, "v2", "hardware.json");

    public void Dispose() => Directory.Delete(_dir, true);

    private sealed class Fake(RawHardware raw) : IHardwareQueries
    {
        public Action OnDisks { get; init; } = () => { };

        public RawChassis Chassis() => raw.Chassis!;

        public IReadOnlyList<RawCpu> Cpus() => raw.Cpus!;

        public RawMemory Memory() => raw.Memory!;

        public IReadOnlyList<RawGpu> Gpus() => raw.Gpus!;

        public IReadOnlyList<RawDisk> Disks()
        {
            OnDisks();
            return raw.Disks!;
        }

        public IReadOnlyList<RawBattery> Batteries() => raw.Batteries!;
    }

    [Fact]
    public async Task Cache_round_trips_and_is_not_rewritten()
    {
        var s = new InventoryService(new Fake(DemoPcs.All["intel"]), File);
        Assert.Null(s.Current);
        Assert.True((await s.RefreshAsync()).Changed);
        var again = new InventoryService(new Fake(DemoPcs.All["intel"]), File);
        Assert.True(s.Current!.SameAs(again.Current));
        var stamp = System.IO.File.GetLastWriteTimeUtc(File);
        Assert.False((await again.RefreshAsync()).Changed);
        Assert.Equal(stamp, System.IO.File.GetLastWriteTimeUtc(File));
    }

    [Fact]
    public async Task A_hung_query_does_not_hold_the_rest()
    {
        await new InventoryService(new Fake(DemoPcs.All["intel"]), File).RefreshAsync();
        var s = new InventoryService(new Fake(DemoPcs.All["intel"]) { OnDisks = () => Thread.Sleep(Timeout.Infinite) }, File);
        var sw = System.Diagnostics.Stopwatch.StartNew();
        var u = await s.RefreshAsync(TimeSpan.FromMilliseconds(400));
        Assert.True(sw.ElapsedMilliseconds < 3000);
        Assert.Equal(4, u.Current.Drives.Count);
        Assert.Equal("O Windows não respondeu sobre os discos. Tente Ferramentas → Reparar.", u.Notice);
    }

    [Fact]
    public async Task A_cache_from_another_pc_does_not_fill_the_gaps()
    {
        await new InventoryService(new Fake(DemoPcs.All["intel"]), File).RefreshAsync();
        var s = new InventoryService(new Fake(DemoPcs.All["simples"]) { OnDisks = () => throw new UnauthorizedAccessException() }, File);
        var u = await s.RefreshAsync();
        Assert.DoesNotContain(u.Current.Drives, d => d.Model.Contains("Samsung"));
    }

    [Fact]
    public async Task Damaged_cache_is_ignored()
    {
        Directory.CreateDirectory(Path.GetDirectoryName(File)!);
        System.IO.File.WriteAllText(File, "{ \"Kind\": ");
        var s = new InventoryService(new Fake(DemoPcs.All["amd"]), File);
        Assert.Null(s.Current);
        Assert.True((await s.RefreshAsync()).Changed);
    }
}

public class ReadingsTests
{
    [Fact]
    public void Out_of_range_is_no_reading()
    {
        Assert.Null(ReadingRules.Temp(0));
        Assert.Null(ReadingRules.Temp(126));
        Assert.Equal(125, ReadingRules.Temp(125));
        Assert.Null(ReadingRules.Power(0, 170));
        Assert.Null(ReadingRules.Power(341, 170));
        Assert.Equal(340, ReadingRules.Power(340, 170));
        Assert.Null(ReadingRules.Percent(101));
    }

    [Fact]
    public void Old_numbers_and_clock_jumps_are_stale()
    {
        var now = DateTime.UtcNow;
        Assert.False(ReadingRules.Stale(now.AddSeconds(-5), now));
        Assert.True(ReadingRules.Stale(now.AddSeconds(-5.1), now));
        Assert.True(ReadingRules.Stale(now.AddHours(-1), now));
        Assert.True(ReadingRules.Stale(now.AddHours(1), now));
    }

    [Theory]
    [InlineData(new[] { 96.0, 96, 60 }, true)]
    [InlineData(new[] { 60.0, 99, 60 }, false)]
    [InlineData(new[] { 99.0, 99 }, false)]
    [InlineData(new[] { 60.0, 95, 95, 95 }, true)]
    public void One_spike_never_warns(double[] last, bool hot) => Assert.Equal(hot, ReadingRules.Sustained(last, gpu: false));

    [Theory]
    [InlineData(58, false, Heat.Normal)]
    [InlineData(85, false, Heat.Hot)]
    [InlineData(95, false, Heat.VeryHot)]
    [InlineData(82, true, Heat.Normal)]
    [InlineData(83, true, Heat.Hot)]
    [InlineData(92, true, Heat.VeryHot)]
    public void Heat_verdict(double t, bool gpu, Heat heat) => Assert.Equal(heat, ReadingRules.HeatOf(t, gpu));

    [Theory]
    [InlineData(0, "0 B")]
    [InlineData(999, "999 B")]
    [InlineData(1024L * 1024 * 999, "999 MB")]
    [InlineData(1024L * 1024 * 1024 * 1023, "1 TB")]
    [InlineData(1024L * 1024 * 1024 * 931, "931 GB")]
    [InlineData(1610612736, "1,5 GB")]
    public void Sizes(long bytes, string text) => Assert.Equal(text, Fmt.SizeText(bytes));

    [Fact]
    public void Formatting()
    {
        Assert.Equal("58 °C, normal", Fmt.Temp(58.4, false));
        Assert.Equal("—", Fmt.Temp(null, true));
        Assert.Equal("1.234", Fmt.Number(1234));
        Assert.Equal("parada, normal com a placa fria", ReadingRules.FanText(0, 45));
    }
}

public class PartTextsTests
{
    private static readonly Dictionary<string, PartReading> None = [];

    public static TheoryData<string> Pcs => [.. DemoPcs.All.Keys];

    private static Inventory Pc(string name) => InventoryRules.Build(DemoPcs.All[name], null);

    [Theory]
    [MemberData(nameof(Pcs))]
    public void Every_part_has_a_label_and_a_sheet_even_without_readings(string pc)
    {
        var i = Pc(pc);
        foreach (var id in PartTexts.Order(i))
        {
            var label = PartTexts.Label(id, i, None, []);
            Assert.NotEqual("", label.Name);
            Assert.StartsWith(label.Name, label.AccessibleName);
            var sheet = PartTexts.Sheet(id, i, None, []);
            Assert.InRange(PartTexts.Hover(id, i, None, []).Count, 1, 5);
            Assert.StartsWith("Ver tudo em Hardware", sheet.Actions[^1].Label);
            Assert.All(sheet.Actions, a => Assert.Equal(a.Tag, NavigationModel.TagOf(NavigationModel.Resolve(a.Tag))));
            Assert.All(sheet.Rows, r => Assert.False(string.IsNullOrWhiteSpace(r.Value)));
        }
    }

    [Fact]
    public void Labels_say_what_the_number_is()
    {
        var i = Pc("intel");
        var r = new Dictionary<string, PartReading>
        {
            ["cpu"] = new() { Temp = 58, Load = 32 },
            ["gpu0"] = new() { Temp = 62 },
            ["drive0"] = new() { Free = 361L << 30, Total = 931L << 30 },
        };
        Assert.Equal("Processador, 58 graus, normal", PartTexts.Label("cpu", i, r, []).AccessibleName);
        Assert.Equal(("58", "°C"), (PartTexts.Label("cpu", i, r, []).Value, PartTexts.Label("cpu", i, r, []).Unit));
        Assert.Equal("Placa de vídeo 1", PartTexts.Label("gpu0", i, r, []).Name);
        Assert.Equal(("361", "GB livres"), (PartTexts.Label("drive0", i, r, []).Value, PartTexts.Label("drive0", i, r, []).Unit));
        Assert.Equal("Disco C:", PartTexts.Name("drive0", i));
        Assert.Equal("Disco C: e D:", PartTexts.Name("drive0", Pc("mini")));
        r["cpu"] = new() { Load = 32 };
        Assert.Equal("% de uso", PartTexts.Label("cpu", i, r, []).Unit);
        r["gpu0"] = new() { State = "dormindo, economizando bateria" };
        Assert.Equal("dormindo, economizando bateria", PartTexts.Label("gpu0", i, r, []).Caption);
        var hot = new Finding { Id = "hot-cpu", Title = "", Detail = "", Glyph = "", PartId = "cpu", Word = "muito quente" };
        r["cpu"] = new() { Temp = 96 };
        Assert.Equal("Processador, 96 graus, aviso: muito quente", PartTexts.Label("cpu", i, r, [hot]).AccessibleName);
    }

    [Fact]
    public void Every_amber_word_has_its_line_and_information_costs_nothing()
    {
        var i = Pc("intel");
        var r = new Dictionary<string, PartReading>
        {
            ["cpu"] = new() { Temp = 97, Hot = true },
            ["drive2"] = new() { Free = 10L << 30, Total = 465L << 30 },
        };
        var f = PartFindings.From(i, r);
        Assert.Contains(f, x => x.PartId == "cpu" && x.Word == "muito quente");
        Assert.Contains(f, x => x.Title == "HD F: começando a falhar" && x.Weight == 15 && x.Word == "falhando");
        Assert.Contains(f, x => x.Id == "xmp" && x.Weight == 0 && x.Word is null && x.Group == FindingGroup.NeedsYou);
        Assert.Contains(f, x => x.Id == "nomonitor-gpu1" && x.Group == FindingGroup.Information);
        Assert.Single(f, x => x.Word == "cheio");
        Assert.All(f.Where(x => x.Group == FindingGroup.Information), x => Assert.Equal(0, x.Weight));
        Assert.All(f, x => Assert.Equal(x.Page ?? "home", NavigationModel.TagOf(NavigationModel.Resolve(x.Page ?? "home")) is "inicio" ? "home" : x.Page));
        Assert.Empty(PartFindings.From(Pc("vm"), r));
        Assert.Empty(PartFindings.From(Inventory.Generic, r));
        Assert.Contains(PartFindings.From(Pc("simples"), None), x => x.Id == "battery" && x.Word == "gasta");
        Assert.Equal(f.Count, PartFindings.Merge(f, f, i).Count);
    }

    [Theory]
    [InlineData(100, 0, "Seu PC está em ordem.")]
    [InlineData(90, 1, "Seu PC está em ordem.")]
    [InlineData(89, 1, "Dá para melhorar 1 coisa.")]
    [InlineData(70, 3, "Dá para melhorar 3 coisas.")]
    [InlineData(69, 3, "Seu PC precisa de atenção.")]
    public void Verdict(int score, int problems, string text) =>
        Assert.Equal(text, new HealthReport(score, Enumerable.Range(0, problems).Select(k => new Finding { Id = k + "", Title = "", Detail = "", Glyph = "" }).ToList()).Verdict);
}

public class SceneTests
{
    public static TheoryData<string> Pcs => [.. DemoPcs.All.Keys, "generico"];

    private static Inventory Pc(string name) => name == "generico" ? Inventory.Generic : InventoryRules.Build(DemoPcs.All[name], null);

    [Theory]
    [MemberData(nameof(Pcs))]
    public void Drawing_is_sound(string pc)
    {
        CultureInfo.CurrentCulture = CultureInfo.GetCultureInfo("pt-BR");
        var scene = SceneLayout.Build(Pc(pc));
        Assert.NotEmpty(scene.Parts);
        Assert.Equal(scene.Parts.Count, scene.Parts.Select(p => p.Id).Distinct().Count());
        for (var a = 0; a < scene.Parts.Count; a++)
        {
            for (var b = a + 1; b < scene.Parts.Count; b++)
            {
                Assert.False(scene.Parts[a].Box.Intersects(scene.Parts[b].Box), $"{pc}: {scene.Parts[a].Id} em cima de {scene.Parts[b].Id}");
            }
        }

        foreach (var p in scene.Parts)
        {
            Assert.True(p.Box.Contains(p.Anchor.X, p.Anchor.Y), $"{pc}: âncora de {p.Id}");
            Assert.True(scene.Bounds.Contains(p.Box.X, p.Box.Y) && scene.Bounds.Contains(p.Box.Right, p.Box.Bottom));
        }

        var shapes = scene.Board.Concat(scene.Cables).Concat(scene.Parts.SelectMany(p => p.Shapes)).Select(s => s.PathData).Concat(scene.Parts.SelectMany(p => p.Fans).Select(f => f.BladesData)).ToList();
        foreach (var data in shapes)
        {
            Assert.Matches(new Regex(@"^(F1 )?([MLCQAZ]|-?\d+(\.\d+)?|[ ,])+$"), data);
        }

        Assert.True(scene.Parts.Sum(p => p.Shapes.Count) + scene.Board.Count < 160, $"{pc}: {scene.Parts.Sum(p => p.Shapes.Count)} elementos");
    }

    [Theory]
    [MemberData(nameof(Pcs))]
    public void Every_part_is_drawn_up_to_the_limits(string pc)
    {
        var i = Pc(pc);
        var drawn = SceneLayout.Build(i).Parts.Select(p => p.Id).ToHashSet();
        Assert.Contains("cpu", drawn);
        Assert.Contains("ram", drawn);
        var missing = PartTexts.Order(i).Where(id => !drawn.Contains(id)).ToList();
        Assert.Equal(missing.Count > 0, SceneLayout.Build(i).Overflow.Count > 0);
    }

    [Fact]
    public void Limits_become_chips()
    {
        var s = SceneLayout.Build(Pc("cheio"));
        Assert.Equal(["+2 placas", "+4 discos"], s.Overflow);
        Assert.Equal(3, s.Parts.Count(p => p.Role == MotionRole.Gpu));
        Assert.Contains(s.Parts, p => p.Id == "cpu1");
    }

    [Fact]
    public void Cards_follow_the_fans()
    {
        var s = SceneLayout.Build(Pc("intel"));
        Assert.Equal([3, 1], s.Parts.Where(p => p.Role == MotionRole.Gpu).Select(p => p.Fans.Count));
        Assert.True(s.Parts.First(p => p.Id == "gpu1").Box.Y > s.Parts.First(p => p.Id == "gpu0").Box.Bottom);
        Assert.Contains(s.Parts.First(p => p.Id == "cpu").Shapes, x => x.Ink == Ink.Igpu);
        Assert.Empty(SceneLayout.Build(Pc("vm")).Parts.SelectMany(p => p.Fans));
        Assert.Empty(SceneLayout.Build(Pc("mini")).Cables); // sem placa e sem disco por cabo
    }

    [Fact]
    public void Labels_never_overlap_nor_leave_the_area()
    {
        foreach (var pc in DemoPcs.All.Keys)
        {
            var scene = SceneLayout.Build(Pc(pc));
            foreach (var (w, h) in new[] { (420.0, 380.0), (560.0, 600.0), (800.0, 640.0), (1200.0, 900.0) })
            {
                var k = Math.Min((w - 300) / scene.Bounds.W, (h - 70) / scene.Bounds.H);
                double ox = (w - (scene.Bounds.W * k)) / 2, oy = 60;
                var view = new RectD(ox, oy, scene.Bounds.W * k, scene.Bounds.H * k);
                var req = scene.Parts.Select(p => new LabelRequest(p.Id, new PointD(ox + ((p.Anchor.X - scene.Bounds.X) * k), oy + ((p.Anchor.Y - scene.Bounds.Y) * k)), p.Side, new SizeD(140, 46))).ToList();
                if (LabelLayout.Place(req, new SizeD(w, h), view) is not { } boxes)
                {
                    continue; // não cabe: a página mostra a lista
                }

                Assert.Equal(req.Count, boxes.Count);
                Assert.All(boxes, b => Assert.True(b.Rect.X >= 0 && b.Rect.Y >= 0 && b.Rect.Right <= w && b.Rect.Bottom <= h, $"{pc} {w}x{h} {b}"));
                foreach (var side in new[] { LabelSide.Left, LabelSide.Right })
                {
                    var ids = req.Where(r => r.Side == side).OrderBy(r => r.Anchor.Y).Select(r => r.PartId).ToList();
                    Assert.Equal(ids, boxes.Where(b => ids.Contains(b.PartId)).OrderBy(b => b.Rect.Y).Select(b => b.PartId));
                }
            }
        }
    }

    [Fact]
    public void Labels_fit_for_common_pcs_at_the_default_window()
    {
        foreach (var pc in new[] { "amd", "intel", "gamer", "simples" })
        {
            var scene = SceneLayout.Build(Pc(pc));
            var req = scene.Parts.Select(p => new LabelRequest(p.Id, p.Anchor, p.Side, new SizeD(150, 46))).ToList();
            Assert.NotNull(LabelLayout.Place(req, new SizeD(900, 700), scene.Bounds));
        }
    }
}

public class InventoryGapsTests
{
    [Fact]
    public void First_run_never_invents_parts()
    {
        var i = InventoryRules.Build(DemoPcs.All["amd"] with { Gpus = null, Memory = null, Disks = null }, null);
        Assert.Empty(i.Gpus);
        Assert.Empty(i.Drives);
        Assert.Empty(i.Ram.Sticks);
        Assert.NotEmpty(SceneLayout.Build(i).Parts);
    }

    [Fact]
    public void Unknown_form_factor_is_not_soldered_and_laptops_get_no_bios_advice()
    {
        var raw = DemoPcs.All["amd"];
        var dimms = raw.Memory!.Dimms.Select(d => d with { FormFactor = 0 }).ToList();
        Assert.False(InventoryRules.Build(raw with { Memory = new RawMemory(4, dimms) }, null).Ram.Soldered);
        var laptop = InventoryRules.Build(DemoPcs.All["intel"] with { Chassis = new RawChassis([10], "", "", "X") }, null);
        Assert.DoesNotContain(PartFindings.From(laptop, new Dictionary<string, PartReading>()), f => f.Id == "xmp");
    }
}
