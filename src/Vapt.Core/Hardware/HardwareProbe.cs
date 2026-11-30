using System.Management;
using System.Runtime.InteropServices;
using System.Security.Cryptography;
using System.Text;
using Microsoft.Win32.SafeHandles;

namespace Vapt.Core.Hardware;

/// <summary>Uma consulta por grupo de peças. Os testes trocam por respostas prontas.</summary>
public interface IHardwareQueries
{
    RawChassis Chassis();

    IReadOnlyList<RawCpu> Cpus();

    RawMemory Memory();

    IReadOnlyList<RawGpu> Gpus();

    IReadOnlyList<RawDisk> Disks();

    IReadOnlyList<RawBattery> Batteries();
}

public static class HardwareProbe
{
    /// <summary>Pergunta tudo ao mesmo tempo. O que não responder a tempo fica nulo, sem segurar o resto.</summary>
    public static async Task<RawHardware> ReadAsync(IHardwareQueries q, TimeSpan perQuery)
    {
        var chassis = Ask(q.Chassis, perQuery);
        var cpus = Ask(q.Cpus, perQuery);
        var memory = Ask(q.Memory, perQuery);
        var gpus = Ask(q.Gpus, perQuery);
        var disks = Ask(q.Disks, perQuery);
        var batteries = Ask(q.Batteries, perQuery);
        return new RawHardware(await chassis, await cpus, await memory, await gpus, await disks, await batteries);
    }

    private static async Task<T?> Ask<T>(Func<T> query, TimeSpan limit)
        where T : class
    {
        var done = new TaskCompletionSource<T?>(TaskCreationOptions.RunContinuationsAsynchronously);
        // Thread própria: um WMI travado não prende o pool do app.
        new Thread(() =>
        {
            try
            {
                done.TrySetResult(query());
            }
            catch (Exception ex)
            {
                Log.Warn("Detecção do hardware: " + ex.Message);
                done.TrySetResult(null);
            }
        })
        { IsBackground = true, Name = "Vapt.Hardware", Priority = ThreadPriority.BelowNormal }.Start();
        return await Task.WhenAny(done.Task, Task.Delay(limit)).ConfigureAwait(false) == done.Task ? await done.Task.ConfigureAwait(false) : null;
    }
}

/// <summary>As respostas do Windows de verdade. Nada aqui acorda disco parado nem placa dormindo.</summary>
public sealed class WindowsHardware : IHardwareQueries
{
    private const string Cim = @"root\cimv2";
    private const string Storage = @"root\Microsoft\Windows\Storage";

    public RawChassis Chassis()
    {
        var types = Query(Cim, "SELECT ChassisTypes FROM Win32_SystemEnclosure").SelectMany(e => e["ChassisTypes"] as ushort[] ?? []).Select(t => (int)t).ToList();
        var cs = Query(Cim, "SELECT Manufacturer, Model FROM Win32_ComputerSystem").FirstOrDefault();
        var uuid = Query(Cim, "SELECT UUID FROM Win32_ComputerSystemProduct").Select(p => S(p["UUID"])).FirstOrDefault() ?? "";
        // Só um resumo do UUID: diz se o cache é desta máquina sem guardar o identificador.
        var hash = Convert.ToHexString(SHA256.HashData(Encoding.UTF8.GetBytes(uuid)))[..16];
        return new RawChassis(types, S(cs?["Manufacturer"]), S(cs?["Model"]), hash);
    }

    public IReadOnlyList<RawCpu> Cpus() =>
        Query(Cim, "SELECT Name, Manufacturer, NumberOfCores, NumberOfLogicalProcessors, SocketDesignation, Architecture FROM Win32_Processor")
            .Select(p => new RawCpu(S(p["Name"]).Trim(), S(p["Manufacturer"]), (int)N(p["NumberOfCores"]), (int)N(p["NumberOfLogicalProcessors"]), S(p["SocketDesignation"]), (int)N(p["Architecture"])))
            .ToList();

    public RawMemory Memory()
    {
        var dimms = Query(Cim, "SELECT DeviceLocator, Capacity, SMBIOSMemoryType, FormFactor, Speed, ConfiguredClockSpeed, Manufacturer FROM Win32_PhysicalMemory")
            .Select(m => new RawDimm(S(m["DeviceLocator"]), (long)N(m["Capacity"]), (int)N(m["SMBIOSMemoryType"]), (int)N(m["FormFactor"]), (int)N(m["Speed"]), (int)N(m["ConfiguredClockSpeed"]), S(m["Manufacturer"]).Trim()))
            .ToList();
        var slots = (int)Query(Cim, "SELECT MemoryDevices FROM Win32_PhysicalMemoryArray").Sum(a => N(a["MemoryDevices"]));
        return new RawMemory(slots, dimms);
    }

    public IReadOnlyList<RawGpu> Gpus()
    {
        var vram = SystemReportBuilder.VramFromRegistry();
        var list = new List<RawGpu>();
        foreach (var g in Query(Cim, "SELECT Name, PNPDeviceID, AdapterRAM, CurrentHorizontalResolution FROM Win32_VideoController"))
        {
            var id = S(g["PNPDeviceID"]);
            // Adaptadores de software (Parsec, Hyper-V, área de trabalho remota) não são PCI.
            if (!id.StartsWith(@"PCI\", StringComparison.OrdinalIgnoreCase))
            {
                continue;
            }

            var name = S(g["Name"]);
            var at = id.IndexOf("VEN_", StringComparison.OrdinalIgnoreCase);
            var vendor = at >= 0 && id.Length >= at + 8 && int.TryParse(id.AsSpan(at + 4, 4), System.Globalization.NumberStyles.HexNumber, null, out var v) ? v : 0;
            var bus = DeviceNode.Number(id, DeviceNode.BusNumber) ?? -1;
            var address = DeviceNode.Number(id, DeviceNode.Address);
            var bytes = vram.TryGetValue(name, out var b) ? b : (long)N(g["AdapterRAM"]);
            list.Add(new RawGpu(name, vendor, bus, address is { } a ? a >> 16 : -1, bytes, id, N(g["CurrentHorizontalResolution"]) > 0));
        }

        // Consumo e ventoinhas só em PC de mesa (no notebook híbrido o driver acordaria a placa).
        if (!SystemInfo.HasBattery && list.Any(g => g.Vendor == 0x10DE))
        {
            foreach (var n in Perf.Nvml.Read())
            {
                var i = list.FindIndex(g => g.Vendor == 0x10DE && g.Bus == n.Bus && g.Device == n.Device);
                if (i >= 0)
                {
                    list[i] = list[i] with { Watts = n.PowerDefaultW > 0 ? n.PowerDefaultW : null, Fans = n.Fans.Count > 0 ? n.Fans.Count : null };
                }
            }
        }

        return list;
    }

    public IReadOnlyList<RawDisk> Disks()
    {
        var letters = new Dictionary<int, List<string>>();
        foreach (var d in DriveInfo.GetDrives().Where(d => d.DriveType is DriveType.Fixed or DriveType.Removable))
        {
            var letter = d.Name[..2];
            if (DiskNumber(letter) is { } n)
            {
                if (!letters.TryGetValue(n, out var l))
                {
                    letters[n] = l = [];
                }

                l.Add(letter);
            }
        }

        var list = new List<RawDisk>();
        foreach (var d in Query(Storage, "SELECT DeviceId, FriendlyName, MediaType, BusType, Size, HealthStatus FROM MSFT_PhysicalDisk"))
        {
            if (int.TryParse(S(d["DeviceId"]), out var n))
            {
                list.Add(new RawDisk(n, S(d["FriendlyName"]), (int)N(d["MediaType"]), (int)N(d["BusType"]), (long)N(d["Size"]), (int)N(d["HealthStatus"]), letters.TryGetValue(n, out var l) ? l : []));
            }
        }

        return list;
    }

    public IReadOnlyList<RawBattery> Batteries()
    {
        if (Query(Cim, "SELECT DeviceID FROM Win32_Battery").Count == 0)
        {
            return [];
        }

        long Sum(string wql, string field) => TryQuery(@"root\wmi", wql).Sum(b => (long)N(b[field]));
        var cycles = TryQuery(@"root\wmi", "SELECT CycleCount FROM BatteryCycleCount").Select(b => (int)N(b["CycleCount"])).DefaultIfEmpty(0).Max();
        return
        [
            new RawBattery(
                Sum("SELECT DesignedCapacity FROM BatteryStaticData", "DesignedCapacity"),
                Sum("SELECT FullChargedCapacity FROM BatteryFullChargedCapacity", "FullChargedCapacity"),
                cycles > 0 ? cycles : null),
        ];
    }

    private static List<ManagementBaseObject> Query(string scope, string wql)
    {
        using var s = new ManagementObjectSearcher(scope, wql);
        return s.Get().Cast<ManagementBaseObject>().ToList();
    }

    private static List<ManagementBaseObject> TryQuery(string scope, string wql)
    {
        try
        {
            return Query(scope, wql);
        }
        catch (Exception ex) when (ex is ManagementException or UnauthorizedAccessException or COMException)
        {
            return [];
        }
    }

    /// <summary>Número do disco físico de uma letra, sem precisar de administrador nem ler o disco.</summary>
    private static int? DiskNumber(string letter)
    {
        using var h = CreateFileW($@"\\.\{letter}", 0, 3, 0, 3, 0, 0);
        return !h.IsInvalid && DeviceIoControl(h, 0x2D1080, 0, 0, out var n, 12, out _, 0) ? n.Number : null;
    }

    [StructLayout(LayoutKind.Sequential)]
    private struct StorageNumber
    {
        public int Type;
        public int Number;
        public int Partition;
    }

    [DllImport("kernel32.dll", CharSet = CharSet.Unicode, SetLastError = true)]
    private static extern SafeFileHandle CreateFileW(string name, uint access, uint share, nint security, uint mode, uint flags, nint template);

    [DllImport("kernel32.dll", SetLastError = true)]
    private static extern bool DeviceIoControl(SafeFileHandle device, uint code, nint input, int inputSize, out StorageNumber output, int outputSize, out int returned, nint overlapped);

    private static string S(object? o) => o?.ToString() ?? "";

    private static double N(object? o) => o is null ? 0 : Convert.ToDouble(o, System.Globalization.CultureInfo.InvariantCulture);
}

/// <summary>Propriedades do dispositivo pelo Gerenciador de Configuração: não passam pelo driver e não acordam nada.</summary>
public static class DeviceNode
{
    internal const uint BusNumber = 23;
    internal const uint Address = 30;
    private const uint PowerData = 32;
    private static readonly Guid Device = new("a45c254e-df1c-4efd-8020-67d146a850e0");

    internal static int? Number(string id, uint property) => Read(id, property) is { Length: >= 4 } b ? BitConverter.ToInt32(b) : null;

    /// <summary>A placa está acordada (D0)? Sem resposta, considera que sim.</summary>
    public static bool Awake(string id) => Read(id, PowerData) is not { Length: >= 8 } b || BitConverter.ToInt32(b, 4) <= 1;

    private static byte[]? Read(string id, uint property)
    {
        if (id.Length == 0 || CM_Locate_DevNodeW(out var node, id, 0) != 0)
        {
            return null;
        }

        var key = new PropertyKey { Group = Device, Id = property };
        var size = 256;
        var buffer = new byte[size];
        return CM_Get_DevNode_PropertyW(node, ref key, out _, buffer, ref size, 0) == 0 ? buffer[..size] : null;
    }

    [StructLayout(LayoutKind.Sequential)]
    private struct PropertyKey
    {
        public Guid Group;
        public uint Id;
    }

    [DllImport("cfgmgr32.dll", CharSet = CharSet.Unicode)]
    private static extern int CM_Locate_DevNodeW(out uint node, string id, uint flags);

    [DllImport("cfgmgr32.dll")]
    private static extern int CM_Get_DevNode_PropertyW(uint node, ref PropertyKey key, out uint type, [Out] byte[] buffer, ref int size, uint flags);
}
