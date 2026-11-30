using System.Text.RegularExpressions;

namespace Vapt.Core.Hardware;

public sealed record RawChassis(IReadOnlyList<int> Types, string Maker, string Model, string Uuid);

/// <summary>Architecture como no Win32_Processor (12 = ARM64).</summary>
public sealed record RawCpu(string Name, string Maker, int Cores, int Threads, string Socket, int Architecture);

public sealed record RawDimm(string Locator, long Bytes, int SmbiosType, int FormFactor, int RatedMts, int ConfiguredMts, string Maker);

public sealed record RawMemory(int Slots, IReadOnlyList<RawDimm> Dimms);

public sealed record RawGpu(string Name, int Vendor, int Bus, int Device, long DedicatedBytes, string DeviceId = "", bool HasMonitor = true, double? Watts = null, int? Fans = null);

/// <summary>MediaType e BusType como no MSFT_PhysicalDisk.</summary>
public sealed record RawDisk(int Number, string Model, int MediaType, int BusType, long Size, int HealthStatus, IReadOnlyList<string> Letters);

public sealed record RawBattery(long DesignMWh, long FullMWh, int? Cycles);

/// <summary>O que o Windows respondeu. Nulo = a consulta falhou; vazio = respondeu que não tem.</summary>
public sealed record RawHardware(
    RawChassis? Chassis,
    IReadOnlyList<RawCpu>? Cpus,
    RawMemory? Memory,
    IReadOnlyList<RawGpu>? Gpus,
    IReadOnlyList<RawDisk>? Disks,
    IReadOnlyList<RawBattery>? Batteries);

/// <summary>Do que o Windows respondeu para as peças do desenho. Sem E/S: tudo aqui é testável.</summary>
public static partial class InventoryRules
{
    private static readonly int[] LaptopChassis = [8, 9, 10, 14, 31, 32];
    private static readonly int[] CompactChassis = [13, 34, 35, 36];
    private static readonly int[] DesktopChassis = [3, 4, 5, 6, 7, 15, 16];
    private static readonly string[] VirtualNames = ["Virtual Machine", "VMware", "VirtualBox", "QEMU", "KVM"];

    public static Inventory Build(RawHardware raw, Inventory? previous)
    {
        var missing = new List<string>();
        // Sem leitura anterior, o que não respondeu fica vazio: nunca uma peça inventada.
        var prev = previous ?? Inventory.Empty;
        if (raw.Chassis is null) missing.Add("o tipo de PC");
        if (raw.Cpus is null) missing.Add("o processador");
        if (raw.Memory is null) missing.Add("a memória");
        if (raw.Gpus is null) missing.Add("as placas de vídeo");
        if (raw.Disks is null) missing.Add("os discos");

        var kind = raw.Chassis is null ? prev.Kind : KindOf(raw);
        var laptop = kind == MachineKind.Laptop;
        var integrated = raw.Gpus?.FirstOrDefault(IsIntegrated);
        var cpus = prev.Cpus.Count > 0 ? prev.Cpus : Inventory.Generic.Cpus;
        if (raw.Cpus is { Count: > 0 } found)
        {
            var igpu = raw.Gpus is null ? prev.Cpus.FirstOrDefault()?.IntegratedGpu : integrated is null ? null : CleanName(integrated.Name);
            cpus = found.Take(2).Select((p, i) => new CpuPart(i == 0 ? "cpu" : "cpu" + i, CleanName(p.Name), SocketOf(p.Socket, kind), p.Cores, p.Threads, i == 0 ? igpu : null)).ToList();
        }

        IReadOnlyList<GpuPart> gpus = raw.Gpus is null
            ? prev.Gpus
            : raw.Gpus.Where(g => !IsIntegrated(g))
                .OrderByDescending(g => g.HasMonitor).ThenByDescending(g => g.DedicatedBytes).ThenBy(g => g.Bus)
                .Select((g, i) => new GpuPart("gpu" + i, CleanName(g.Name), laptop ? 0 : FansOf(g), laptop, laptop && integrated is not null, g.DedicatedBytes, g.Bus, g.Device, g.Vendor, g.DeviceId, g.HasMonitor))
                .ToList();
        if (kind == MachineKind.Virtual)
        {
            gpus = [];
        }

        var listed = new List<string>();
        BatteryPart? battery = null;
        var portable = laptop || (kind == MachineKind.Soc && (raw.Chassis?.Types.Any(LaptopChassis.Contains) ?? prev.Battery is not null));
        if (raw.Batteries is { Count: > 0 } bats)
        {
            if (portable)
            {
                long design = bats.Sum(b => b.DesignMWh), full = bats.Sum(b => b.FullMWh);
                battery = new BatteryPart("battery", design > 0 ? design : null, full > 0 ? full : null, bats.Max(b => b.Cycles));
            }
            else
            {
                // Bateria em PC de mesa é o nobreak: fica na lista, fora do desenho.
                listed.Add("Nobreak");
            }
        }
        else if (portable && raw.Batteries is null)
        {
            battery = prev.Battery;
        }

        var drives = raw.Disks is null ? prev.Drives : Drives(raw.Disks, listed);
        var uuid = raw.Chassis?.Uuid ?? prev.Signature.Split('|')[0];
        return new Inventory($"{uuid}|{cpus.FirstOrDefault()?.Name}", kind, cpus, raw.Memory is null ? prev.Ram : Ram(raw.Memory), gpus, drives, battery, listed, missing);
    }

    private static MachineKind KindOf(RawHardware raw)
    {
        var c = raw.Chassis!;
        if (VirtualNames.Any(v => c.Model.Contains(v, StringComparison.OrdinalIgnoreCase) || c.Maker.Contains(v, StringComparison.OrdinalIgnoreCase)))
        {
            return MachineKind.Virtual;
        }

        if (raw.Cpus?.FirstOrDefault() is { } cpu && (cpu.Architecture == 12 || !(cpu.Maker.Contains("AMD", StringComparison.OrdinalIgnoreCase) || cpu.Maker.Contains("Intel", StringComparison.OrdinalIgnoreCase))))
        {
            return MachineKind.Soc;
        }

        return c.Types.Any(LaptopChassis.Contains) ? MachineKind.Laptop
            : c.Types.Any(CompactChassis.Contains) ? MachineKind.Compact
            : c.Types.Any(DesktopChassis.Contains) ? MachineKind.Desktop
            : raw.Batteries is { Count: > 0 } ? MachineKind.Laptop : MachineKind.Desktop;
    }

    private static SocketStyle SocketOf(string socket, MachineKind kind)
    {
        bool Has(string s) => socket.Contains(s, StringComparison.OrdinalIgnoreCase);
        return kind == MachineKind.Laptop ? SocketStyle.Soldered
            : Has("AM4") || Has("AM3") ? SocketStyle.PinsLever
            : Has("AM5") || Has("LGA") ? SocketStyle.Frame
            : SocketStyle.Generic;
    }

    /// <summary>
    /// Vídeo do processador: barramento 0, sem memória própria ou, nas APUs da AMD (que ficam num
    /// barramento interno e reservam memória), pelo nome sem número de placa.
    /// </summary>
    internal static bool IsIntegrated(RawGpu g) =>
        g.Bus == 0
        || g.DedicatedBytes <= 0
        || (g.Vendor == 0x1002 && AmdApu().IsMatch(CleanName(g.Name)))
        || (g.Vendor == 0x8086 && !g.Name.Contains("Arc", StringComparison.OrdinalIgnoreCase));

    // "AMD Radeon Graphics", "AMD Radeon Vega 8 Graphics", "AMD Radeon 780M Graphics", "AMD Radeon R7 Graphics"
    [GeneratedRegex(@"^(AMD )?Radeon( (R\d|(RX )?Vega (\d|1[01])|\d{3}M))?( Graphics)?$", RegexOptions.IgnoreCase)]
    private static partial Regex AmdApu();

    private static int FansOf(RawGpu g)
    {
        var byPower = g.Watts switch { null => g.Fans is > 0 ? 0 : 2, <= 75 => 1, <= 200 => 2, _ => 3 };
        return Math.Clamp(Math.Max(g.Fans ?? 0, byPower), 1, 3);
    }

    private static bool IsSoldered(RawDimm d) =>
        d.SmbiosType is (>= 27 and <= 30) or 35 or 36
        || d.FormFactor is not (0 or 1 or 2 or 8 or 12) // 0 a 2: não informado, não quer dizer soldada
        || (d.Locator.Contains("Controller", StringComparison.OrdinalIgnoreCase) && !d.Locator.Contains("DIMM", StringComparison.OrdinalIgnoreCase));

    private static RamPart Ram(RawMemory m)
    {
        var sticks = m.Dimms.Where(d => !IsSoldered(d)).ToList();
        var soldered = sticks.Count < m.Dimms.Count;
        int? slots = m.Slots >= sticks.Count && m.Slots is > 0 and <= 16 && !(soldered && sticks.Count == 0) ? m.Slots : null;
        var positions = sticks.Select(d => Slot(d.Locator, slots)).ToList();
        if (positions.Contains(null) || positions.Distinct().Count() != positions.Count)
        {
            positions = positions.Select(_ => (int?)null).ToList();
        }

        return new RamPart(
            "ram",
            soldered,
            slots,
            sticks.Select((d, i) => new RamStick(positions[i], d.Bytes, d.Maker)).ToList(),
            m.Dimms.Sum(d => d.Bytes),
            m.Dimms.Count > 0 ? MemoryType(m.Dimms[0].SmbiosType) : "",
            m.Dimms.Select(d => d.ConfiguredMts).DefaultIfEmpty(0).Max(),
            m.Dimms.Select(d => d.RatedMts).DefaultIfEmpty(0).Max());
    }

    /// <summary>"DIMM_A2", "ChannelB-DIMM1", "DIMM 3": a posição do encaixe, ou nulo se não der para entender.</summary>
    internal static int? Slot(string locator, int? slots)
    {
        if (slots is not { } n)
        {
            return null;
        }

        var m = LetterSlot().Match(locator);
        if (m.Success)
        {
            var channel = char.ToUpperInvariant(m.Groups[1].Value[0]) - 'A';
            var number = m.Groups[2].Value[0] - '0';
            // "DIMM_A1" conta de 1; "ChannelA-DIMM0" conta de 0.
            var i = (channel * Math.Max(1, n / 2)) + (locator.Contains("channel", StringComparison.OrdinalIgnoreCase) ? number : number - 1);
            return i >= 0 && i < n ? i : null;
        }

        m = NumberSlot().Match(locator);
        return m.Success && int.TryParse(m.Groups[1].Value, out var d) && d < n ? d : null;
    }

    [GeneratedRegex(@"(?:CHANNEL\s*|DIMM[_ ]?)([A-D])[-_ ]?(?:DIMM)?[_ ]?(\d)", RegexOptions.IgnoreCase)]
    private static partial Regex LetterSlot();

    [GeneratedRegex(@"DIMM\s*(\d{1,2})$", RegexOptions.IgnoreCase)]
    private static partial Regex NumberSlot();

    private static List<DrivePart> Drives(IReadOnlyList<RawDisk> disks, List<string> listed)
    {
        var list = new List<DrivePart>();
        foreach (var d in disks.Where(d => d.Size > 0).OrderBy(d => d.Letters.Contains("C:") ? 0 : 1).ThenBy(d => d.Letters.Count > 0 ? d.Letters[0] : "Z:").ThenBy(d => d.Number))
        {
            switch (d.BusType)
            {
                case 4 or 7 or 9 or 12 or 13: // 1394, USB, iSCSI, SD, MMC
                    listed.Add(d.Letters.Count > 0 ? $"{d.Model.Trim()} ({Join(d.Letters)})" : d.Model.Trim());
                    continue;
                case 14 or 15 or 16: // disco virtual e volume de pool: os físicos já aparecem
                    continue;
            }

            var kind = d.BusType == 17 ? DriveKind.Nvme
                : d.MediaType == 3 ? DriveKind.Hdd
                : d.BusType == 11 ? DriveKind.SataSsd
                : DriveKind.SsdUnknown;
            list.Add(new DrivePart("drive" + list.Count, d.Model.Trim(), kind, d.Size, d.Letters, d.HealthStatus, d.Number));
        }

        return list;
    }

    /// <summary>"C:", "C: e D:", "C:, D: e E:".</summary>
    public static string Join(IReadOnlyList<string> items) =>
        items.Count <= 1 ? items.FirstOrDefault() ?? "" : string.Join(", ", items.Take(items.Count - 1)) + " e " + items[^1];

    /// <summary>Nome curto da peça, sem ®, ™, "CPU @ 3.60GHz" nem "with Radeon Graphics".</summary>
    internal static string CleanName(string name)
    {
        var s = Marks().Replace(name, "");
        s = Tail().Replace(s, "");
        return Spaces().Replace(s, " ").Trim();
    }

    [GeneratedRegex(@"\((R|TM|C)\)|®|™", RegexOptions.IgnoreCase)]
    private static partial Regex Marks();

    [GeneratedRegex(@"^\d+(st|nd|rd|th) Gen\s|\s(with|w/)\s.*$|\s@\s.*$|\s\d+-Core Processor.*$|\bCPU\b|\bProcessor\b", RegexOptions.IgnoreCase)]
    private static partial Regex Tail();

    [GeneratedRegex(@"\s+")]
    private static partial Regex Spaces();

    private static string MemoryType(int smbios) => smbios switch
    {
        20 => "DDR",
        21 => "DDR2",
        24 => "DDR3",
        26 => "DDR4",
        27 => "LPDDR",
        28 => "LPDDR2",
        29 => "LPDDR3",
        30 => "LPDDR4",
        34 => "DDR5",
        35 or 36 => "LPDDR5",
        _ => "",
    };
}
