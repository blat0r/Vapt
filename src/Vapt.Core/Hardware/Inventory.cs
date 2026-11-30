using System.Text.Json;

namespace Vapt.Core.Hardware;

public enum MachineKind
{
    Desktop,
    Compact,
    Laptop,
    Virtual,
    Soc,
}

public enum SocketStyle
{
    PinsLever,
    Frame,
    Soldered,
    Generic,
}

public enum DriveKind
{
    Nvme,
    SataSsd,
    Hdd,
    SsdUnknown,
}

public sealed record CpuPart(string Id, string Name, SocketStyle Socket, int Cores, int Threads, string? IntegratedGpu);

/// <summary>Slot nulo: o Windows não disse em qual encaixe o pente está.</summary>
public sealed record RamStick(int? Slot, long Bytes, string Maker);

public sealed record RamPart(string Id, bool Soldered, int? Slots, IReadOnlyList<RamStick> Sticks, long Bytes, string Type, int Mts, int RatedMts);

public sealed record GpuPart(string Id, string Name, int FansDrawn, bool Laptop, bool Hybrid, long DedicatedBytes, int Bus, int Device, int Vendor, string DeviceId, bool HasMonitor);

public sealed record DrivePart(string Id, string Model, DriveKind Kind, long Size, IReadOnlyList<string> Letters, int HealthStatus, int Number)
{
    /// <summary>Fica na placa-mãe (M.2); os outros ligam por cabo.</summary>
    [System.Text.Json.Serialization.JsonIgnore]
    public bool Inside => Kind is DriveKind.Nvme or DriveKind.SsdUnknown;
}

public sealed record BatteryPart(string Id, long? DesignMWh, long? FullMWh, int? Cycles);

/// <summary>As peças do PC, já pelas regras do desenho. Os ids são estáveis: cpu, ram, gpu0…, drive0…, battery.</summary>
public sealed record Inventory(
    string Signature,
    MachineKind Kind,
    IReadOnlyList<CpuPart> Cpus,
    RamPart Ram,
    IReadOnlyList<GpuPart> Gpus,
    IReadOnlyList<DrivePart> Drives,
    BatteryPart? Battery,
    IReadOnlyList<string> Listed,
    IReadOnlyList<string> Missing)
{
    [System.Text.Json.Serialization.JsonIgnore]
    public bool IsLaptop => Kind == MachineKind.Laptop;

    /// <summary>PC de exemplo, enquanto as peças de verdade não foram lidas.</summary>
    [System.Text.Json.Serialization.JsonIgnore]
    public bool IsGeneric => Signature.Length == 0;

    /// <summary>Igual para o desenho e os rótulos (ignora o que não respondeu desta vez).</summary>
    public bool SameAs(Inventory? other) => other is not null && Key(this) == Key(other);

    private static string Key(Inventory i) => JsonSerializer.Serialize(i with { Missing = [] });

    /// <summary>Nada lido ainda.</summary>
    public static Inventory Empty { get; } = new("", MachineKind.Desktop, [], new RamPart("ram", false, null, [], 0, "", 0, 0), [], [], null, [], []);

    public static Inventory Generic { get; } = new(
        "",
        MachineKind.Desktop,
        [new CpuPart("cpu", "", SocketStyle.PinsLever, 0, 0, null)],
        new RamPart("ram", false, 4, [new RamStick(1, 0, ""), new RamStick(3, 0, "")], 0, "", 0, 0),
        [new GpuPart("gpu0", "", 2, false, false, 0, -1, -1, 0, "", true)],
        [new DrivePart("drive0", "", DriveKind.Nvme, 0, [], 0, -1)],
        null,
        [],
        []);
}
