using Vapt.Core.Hardware;
using Vapt.Core.Perf;

namespace Vapt.Core.Home;

/// <summary>
/// Leituras do Início. NVIDIA vem direto do driver (NVML); processador, memória, discos e bateria, do
/// Windows. O LibreHardwareMonitor pesa uns 20 MB, então só entra quando dá algo que o resto não dá:
/// a temperatura do processador (administrador + PawnIO) ou uma placa AMD/Intel dedicada.
/// </summary>
public sealed class HomeSensors : IDisposable
{
    private static readonly TimeSpan Interval = TimeSpan.FromSeconds(2);

    private readonly CancellationTokenSource _stop = new();
    private readonly ManualResetEventSlim _wake = new(false);
    private readonly AutoResetEvent _nvidiaWake = new(false);
    private readonly SystemInfo.CpuMeter _cpu = new();
    private readonly Dictionary<string, List<double>> _temps = [];
    private readonly Dictionary<string, DateTime> _tempAt = [];
    private readonly IDisposable? _lease;
    private readonly bool _cpuSensors;
    private readonly Inventory _inventory;
    private volatile IReadOnlyList<NvidiaGpu> _nvidia = [];
    private long _nvidiaAt;
    private DateTime _nvidiaRest;
    private Dictionary<string, (long Free, long Total)> _drives = [];
    private DateTime _drivesAt;
    private volatile bool _paused;
    private volatile bool _background;

    public HomeSensors(Inventory inventory)
    {
        _inventory = inventory;
        _cpuSensors = Elevation.IsAdministrator && SensorHub.PawnIoInstalled && inventory.Kind != MachineKind.Virtual;
        var lhmGpu = inventory.Gpus.Any(g => g.Vendor is 0x1002 or 0x8086 && !g.Hybrid);
        var scope = (_cpuSensors ? SensorScope.Cpu : 0) | (lhmGpu ? SensorScope.Gpu : 0);
        if (scope != 0)
        {
            _lease = SensorHub.Acquire(scope, Interval);
        }

        Start(MainLoop, "Vapt.Home");
        if (inventory.Gpus.Any(g => g.Vendor == 0x10DE))
        {
            // Thread própria: um driver travado não para o resto das leituras.
            Start(NvidiaLoop, "Vapt.Home.Nvml");
        }
    }

    /// <summary>Disparado fora da thread da interface.</summary>
    public event Action<IReadOnlyDictionary<string, PartReading>>? Updated;

    public bool Paused
    {
        get => _paused;
        set => _paused = value;
    }

    /// <summary>Janela minimizada: lê a cada 5 s.</summary>
    public bool Background
    {
        set
        {
            _background = value;
            _wake.Set();
            _nvidiaWake.Set();
        }
    }

    public void Dispose()
    {
        _stop.Cancel();
        _wake.Set();
        _nvidiaWake.Set();
        _lease?.Dispose();
    }

    private static void Start(ThreadStart loop, string name) =>
        new Thread(loop) { IsBackground = true, Name = name, Priority = ThreadPriority.BelowNormal }.Start();

    private void Wait()
    {
        _wake.Wait(_background ? TimeSpan.FromSeconds(5) : Interval);
        _wake.Reset();
    }

    private void NvidiaLoop()
    {
        while (!_stop.IsCancellationRequested)
        {
            try
            {
                // Placa de notebook dormindo: nem pergunta ao driver, para não acordar. E perguntar sempre
                // não a deixa dormir: ociosa, espera um minuto até a próxima pergunta.
                if (!_paused && DateTime.UtcNow >= _nvidiaRest && _inventory.Gpus.Any(g => g.Vendor == 0x10DE && Awake(g)))
                {
                    _nvidia = Nvml.Read();
                    Volatile.Write(ref _nvidiaAt, DateTime.UtcNow.Ticks);
                    if (_inventory.Gpus.Any(g => g.Hybrid) && _nvidia.All(n => n.LoadPercent < 3))
                    {
                        _nvidiaRest = DateTime.UtcNow.AddSeconds(60);
                    }
                }
            }
            catch (Exception ex)
            {
                Log.Warn("Leitura da placa de vídeo: " + ex.Message);
            }

            _nvidiaWake.WaitOne(_background ? TimeSpan.FromSeconds(5) : Interval);
        }
    }

    private void MainLoop()
    {
        while (!_stop.IsCancellationRequested)
        {
            try
            {
                var readings = Read(DateTime.UtcNow);
                if (!_paused && !_stop.IsCancellationRequested)
                {
                    Updated?.Invoke(readings);
                }
            }
            catch (Exception ex)
            {
                Log.Warn("Leituras do Início: " + ex.Message);
            }

            Wait();
        }
    }

    private static bool Awake(GpuPart g) => !g.Hybrid || DeviceNode.Awake(g.DeviceId);

    private Dictionary<string, PartReading> Read(DateTime now)
    {
        var map = new Dictionary<string, PartReading>();
        // Biblioteca travada ou PC voltando da suspensão: número parado não vale.
        var hubAt = SensorHub.ReadAt;
        var summary = _cpuSensors && !ReadingRules.Stale(hubAt, now) ? SensorHub.Summary : null;
        var load = ReadingRules.Percent(_cpu.Sample() * 100);
        foreach (var c in _inventory.Cpus)
        {
            // Com dois processadores, a leitura é do primeiro.
            var temp = c.Id == "cpu" ? ReadingRules.Temp(summary?.CpuTemp) : null;
            map[c.Id] = new PartReading
            {
                At = now,
                Load = load,
                Temp = temp,
                ClockMHz = summary?.CpuClock,
                PowerW = c.Id == "cpu" ? ReadingRules.Power(summary?.CpuPower, null) : null,
                NeedsPermission = !_cpuSensors && _inventory.Kind != MachineKind.Virtual,
                Hot = Track(c.Id, temp, hubAt, gpu: false),
            };
        }

        var (total, available) = SystemInfo.Memory();
        map[_inventory.Ram.Id] = new PartReading { At = now, Used = total - available, Total = total, Load = total > 0 ? (total - available) * 100.0 / total : null };

        var nvidiaAt = new DateTime(Volatile.Read(ref _nvidiaAt), DateTimeKind.Utc);
        var nvidia = ReadingRules.Stale(nvidiaAt, now) ? [] : _nvidia;
        foreach (var g in _inventory.Gpus)
        {
            map[g.Id] = !Awake(g)
                ? new PartReading { At = now, State = "dormindo, economizando bateria" }
                : Match(g, _inventory, nvidia) is { } n ? FromNvidia(g, n, nvidiaAt) : FromHub(g, now, hubAt);
        }

        if (now - _drivesAt > TimeSpan.FromSeconds(10))
        {
            _drivesAt = now;
            _drives = ReadDrives();
        }

        foreach (var d in _inventory.Drives)
        {
            map[d.Id] = _drives.TryGetValue(d.Id, out var s) ? new PartReading { At = now, Free = s.Free, Total = s.Total, Used = s.Total - s.Free } : new PartReading { At = now };
        }

        if (_inventory.Battery is { } b)
        {
            var (percent, state) = SystemInfo.Battery();
            map[b.Id] = new PartReading { At = now, Load = percent, State = state };
        }

        return map;
    }

    /// <summary>A leitura certa para a placa certa: pela posição no PCI; sem ela, só se não houver dúvida.</summary>
    internal static NvidiaGpu? Match(GpuPart g, Inventory inventory, IReadOnlyList<NvidiaGpu> nvidia)
    {
        if (g.Vendor != 0x10DE)
        {
            return null;
        }

        return nvidia.FirstOrDefault(n => n.Bus >= 0 && n.Bus == g.Bus && n.Device == g.Device)
            ?? (nvidia.Count == 1 && inventory.Gpus.Count(x => x.Vendor == 0x10DE) == 1 ? nvidia[0] : null);
    }

    private PartReading FromNvidia(GpuPart g, NvidiaGpu n, DateTime now)
    {
        var temp = ReadingRules.Temp(n.TempC);
        return new PartReading
        {
            At = now,
            Temp = temp,
            Load = ReadingRules.Percent(n.LoadPercent),
            ClockMHz = n.CoreMHz > 0 ? n.CoreMHz : null,
            PowerW = ReadingRules.Power(n.PowerW, n.PowerLimitW),
            PowerLimitW = n.PowerLimitW > 0 ? n.PowerLimitW : null,
            Used = (long)n.VramUsed,
            Total = (long)n.VramTotal,
            Fans = n.Fans.Select(f => (double)f).ToList(),
            Hot = Track(g.Id, temp, now, gpu: true),
        };
    }

    private PartReading FromHub(GpuPart g, DateTime now, DateTime hubAt)
    {
        // Duas placas do mesmo fabricante fora do NVML: não dá para saber qual é qual.
        var mark = g.Vendor switch { 0x1002 => "gpu-amd", 0x8086 => "gpu-intel", _ => null };
        if (_lease is null || mark is null || ReadingRules.Stale(hubAt, now) || _inventory.Gpus.Count(x => x.Vendor == g.Vendor) > 1)
        {
            return new PartReading { At = now };
        }

        var integrated = _inventory.Cpus.FirstOrDefault()?.IntegratedGpu;
        var all = SensorHub.Readings.Where(r => r.Id.Contains(mark, StringComparison.OrdinalIgnoreCase)
            && (integrated is null || !InventoryRules.CleanName(r.Hardware).Equals(integrated, StringComparison.OrdinalIgnoreCase))).ToList();
        double? V(SensorKind kind, params string[] names) =>
            names.Select(n => all.FirstOrDefault(r => r.Kind == kind && r.Value > 0 && r.Name.Contains(n, StringComparison.OrdinalIgnoreCase))).FirstOrDefault(r => r is not null)?.Value;
        long? Gb(params string[] names) => V(SensorKind.Data, names) is { } v ? (long)(v * 1024 * 1024 * 1024) : null;
        var temp = ReadingRules.Temp(V(SensorKind.Temperature, "GPU Core"));
        return new PartReading
        {
            At = now,
            Temp = temp,
            HotSpot = ReadingRules.Temp(V(SensorKind.Temperature, "Hot Spot")),
            Load = all.Count > 0 ? ReadingRules.Percent(V(SensorKind.Load, "GPU Core", "D3D 3D") ?? 0) : null,
            ClockMHz = V(SensorKind.Clock, "GPU Core"),
            PowerW = ReadingRules.Power(V(SensorKind.Power, "GPU Package", "GPU Power", "GPU Core"), null),
            Used = Gb("GPU Memory Used", "D3D Dedicated Memory Used"),
            Total = Gb("GPU Memory Total") ?? (g.DedicatedBytes > 0 ? g.DedicatedBytes : null),
            Hot = Track(g.Id, temp, hubAt, gpu: true),
        };
    }

    /// <summary>Guarda as últimas leituras. A mesma amostra vista duas vezes conta uma só.</summary>
    private bool Track(string id, double? temp, DateTime at, bool gpu)
    {
        if (temp is not { } t)
        {
            _temps.Remove(id);
            _tempAt.Remove(id);
            return false;
        }

        if (!_temps.TryGetValue(id, out var list))
        {
            _temps[id] = list = [];
        }

        if (!_tempAt.TryGetValue(id, out var last) || last != at)
        {
            _tempAt[id] = at;
            list.Add(t);
        }

        if (list.Count > 3)
        {
            list.RemoveAt(0);
        }

        return ReadingRules.Sustained(list, gpu);
    }

    private Dictionary<string, (long Free, long Total)> ReadDrives()
    {
        var map = new Dictionary<string, (long, long)>();
        foreach (var d in _inventory.Drives.Where(d => d.Letters.Count > 0))
        {
            long free = 0, total = 0;
            foreach (var letter in d.Letters)
            {
                try
                {
                    var info = new DriveInfo(letter);
                    if (info.IsReady)
                    {
                        free += info.TotalFreeSpace;
                        total += info.TotalSize;
                    }
                }
                catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or ArgumentException)
                {
                }
            }

            if (total > 0)
            {
                map[d.Id] = (free, total);
            }
        }

        return map;
    }
}
