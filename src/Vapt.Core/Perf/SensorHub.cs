using LibreHardwareMonitor.Hardware;

namespace Vapt.Core.Perf;

public enum SensorKind
{
    Temperature,
    Clock,
    Load,
    Power,
    Fan,
    Voltage,
    Data,
    Other,
}

public sealed record SensorReading(
    string Hardware,
    string HardwareKind,
    string Name,
    SensorKind Kind,
    float Value,
    float Min,
    float Max,
    string Id = "")
{
    public string Unit => Kind switch
    {
        SensorKind.Temperature => "°C",
        SensorKind.Clock => "MHz",
        SensorKind.Load => "%",
        SensorKind.Power => "W",
        SensorKind.Fan => "RPM",
        SensorKind.Voltage => "V",
        SensorKind.Data => "GB",
        _ => "",
    };

    public string Format(float v) => Kind switch
    {
        SensorKind.Voltage => $"{v:0.000} V",
        SensorKind.Power => $"{v:0.0} W",
        SensorKind.Data => $"{v:0.0} GB",
        SensorKind.Fan or SensorKind.Clock => $"{v:0} {Unit}",
        _ => $"{v:0} {Unit}",
    };
}

/// <summary>Os números principais (para os blocos do topo, o overlay e o stress test).</summary>
public sealed record SensorSummary(
    float? CpuTemp,
    float? CpuLoad,
    float? CpuClock,
    float? CpuPower,
    string CpuName,
    float? GpuTemp,
    float? GpuHotspot,
    float? GpuLoad,
    float? GpuClock,
    float? GpuMemClock,
    float? GpuPower,
    float? VramUsedGb,
    float? VramTotalGb,
    string GpuName,
    float? RamLoad);

/// <summary>Que parte do PC alguém quer ler (cada parte desligada não custa nada).</summary>
[Flags]
public enum SensorScope
{
    Cpu = 1,
    Gpu = 2,
    Memory = 4,

    /// <summary>Placa-mãe e controladores de ventoinha.</summary>
    Board = 8,
    Storage = 16,
    All = 31,
}

/// <summary>O que o LibreHardwareMonitor liga para cada escopo.</summary>
internal readonly record struct ComputerOptions(SensorScope Scope)
{
    public bool IsCpuEnabled => Scope.HasFlag(SensorScope.Cpu);

    public bool IsGpuEnabled => Scope.HasFlag(SensorScope.Gpu);

    public bool IsMemoryEnabled => Scope.HasFlag(SensorScope.Memory);

    public bool IsMotherboardEnabled => Scope.HasFlag(SensorScope.Board);

    public bool IsControllerEnabled => Scope.HasFlag(SensorScope.Board);

    public bool IsStorageEnabled => Scope.HasFlag(SensorScope.Storage);

    /// <summary>Só a thread dos sensores chama: ligar e desligar mexe na lista que ela percorre.</summary>
    public void ApplyTo(Computer computer)
    {
        computer.IsMotherboardEnabled = IsMotherboardEnabled;
        computer.IsCpuEnabled = IsCpuEnabled;
        computer.IsMemoryEnabled = IsMemoryEnabled;
        computer.IsGpuEnabled = IsGpuEnabled;
        computer.IsControllerEnabled = IsControllerEnabled;
        computer.IsStorageEnabled = IsStorageEnabled;
    }
}

/// <summary>Junta os pedidos de quem está usando os sensores.</summary>
public static class SensorPolicy
{
    public static readonly TimeSpan Default = TimeSpan.FromSeconds(1);
    private static readonly TimeSpan BackgroundFloor = TimeSpan.FromSeconds(5);
    private static readonly TimeSpan BatteryFloor = TimeSpan.FromSeconds(2);

    /// <summary>União dos escopos e o menor intervalo (ninguém usando: nada, 1 s).</summary>
    public static (SensorScope Scope, TimeSpan Interval) Effective(IEnumerable<(SensorScope Scope, TimeSpan Interval)> users)
    {
        SensorScope scope = 0;
        TimeSpan? interval = null;
        foreach (var u in users)
        {
            scope |= u.Scope;
            interval = interval is { } i && i < u.Interval ? i : u.Interval;
        }

        return (scope, interval ?? Default);
    }

    /// <summary>
    /// Minimizado ou na bateria, as concessões ficam mais lentas. Quem usa Acquire()/Release() não:
    /// o overlay e o stress rodam com o Vapt minimizado e precisam de tudo a cada 1 s.
    /// </summary>
    internal static (SensorScope Scope, TimeSpan Interval) Plan(
        IEnumerable<(SensorScope Scope, TimeSpan Interval)> leases, int legacy, bool background, bool battery)
    {
        var floor = background ? BackgroundFloor : battery ? BatteryFloor : TimeSpan.Zero;
        var users = leases.Select(l => (l.Scope, l.Interval < floor ? floor : l.Interval));
        return Effective(legacy > 0 ? users.Append((SensorScope.All, Default)) : users);
    }
}

/// <summary>
/// Sensores do PC pelo LibreHardwareMonitor (MPL-2.0), lidos numa thread própria (a única que
/// toca nele) e compartilhados por todas as telas. Liga quando alguém usa, só as partes pedidas, e
/// desliga sozinho depois.
/// Temperatura e consumo da CPU precisam do driver PawnIO (o WinRing0 antigo é bloqueado pelo
/// Defender); a GPU, a RAM e os discos funcionam sem ele.
/// </summary>
public static class SensorHub
{
    private static readonly Lock Gate = new();
    private static readonly AutoResetEvent Changed = new(false);
    private static readonly TimeSpan MaxWait = TimeSpan.FromSeconds(5);
    private static readonly List<Lease> Leases = [];
    private static Thread? _thread;
    private static int _users;
    private static int _acquires;
    private static bool _background;
    private static volatile IReadOnlyList<SensorReading> _readings = [];
    private static volatile SensorSummary? _summary;

    public static IReadOnlyList<SensorReading> Readings => _readings;

    public static SensorSummary? Summary => _summary;

    /// <summary>Quando foi a última leitura (para não mostrar número parado como se fosse de agora).</summary>
    public static DateTime ReadAt => new(Volatile.Read(ref _readAt), DateTimeKind.Utc);

    private static long _readAt;

    public static bool Ready => _summary is not null;

    /// <summary>Disparado (fora da thread da interface) a cada leitura.</summary>
    public static event Action? Updated;

    /// <summary>O driver que dá acesso à temperatura e ao consumo da CPU.</summary>
    public static bool PawnIoInstalled
    {
        get
        {
            using var key = Microsoft.Win32.Registry.LocalMachine.OpenSubKey(@"SYSTEM\CurrentControlSet\Services\PawnIO");
            return key is not null;
        }
    }

    /// <summary>Sem ninguém usando por este tempo, desliga.</summary>
    internal static TimeSpan IdleTimeout { get; set; } = TimeSpan.FromSeconds(15);

    internal static (int Leases, int Legacy) Users
    {
        get
        {
            lock (Gate)
            {
                return (Leases.Count, _users);
            }
        }
    }

    /// <summary>Começa a ler tudo a cada segundo (contagem de uso: cada tela chama Acquire/Release).</summary>
    public static void Acquire()
    {
        lock (Gate)
        {
            _users++;
            Wake();
        }
    }

    public static void Release()
    {
        lock (Gate)
        {
            _users = Math.Max(0, _users - 1);
            Changed.Set();
        }
    }

    /// <summary>
    /// Lê só o escopo pedido, no ritmo pedido (1 s se não disser), até o Dispose.
    /// Ao contrário do Acquire(), fica mais lento minimizado ou na bateria.
    /// </summary>
    public static IDisposable Acquire(SensorScope scope = SensorScope.All, TimeSpan? interval = null)
    {
        var every = interval ?? SensorPolicy.Default;
        ArgumentOutOfRangeException.ThrowIfLessThanOrEqual(every, TimeSpan.Zero, nameof(interval));
        var lease = new Lease(scope, every);
        lock (Gate)
        {
            Leases.Add(lease);
            Wake();
        }

        return lease;
    }

    /// <summary>Vapt minimizado: as concessões passam a ler no máximo a cada 5 s.</summary>
    public static void SetBackground(bool background)
    {
        lock (Gate)
        {
            _background = background;
            Changed.Set();
        }
    }

    /// <summary>Com o Gate na mão: garante a thread viva e faz ela olhar os pedidos de novo.</summary>
    private static void Wake()
    {
        _acquires++;
        Changed.Set();
        if (_thread is not { IsAlive: true })
        {
            _thread = new Thread(Loop) { IsBackground = true, Name = "Vapt.Sensors", Priority = ThreadPriority.BelowNormal };
            _thread.Start();
        }
    }

    private sealed class Lease(SensorScope scope, TimeSpan interval) : IDisposable
    {
        public (SensorScope Scope, TimeSpan Interval) Wanted => (scope, interval);

        public void Dispose()
        {
            lock (Gate)
            {
                Leases.Remove(this); // por referência: a segunda vez não acha nada
                Changed.Set();
            }
        }
    }

    private static bool InUse => _users > 0 || Leases.Count > 0;

    private static (SensorScope Scope, TimeSpan Interval) Plan() =>
        SensorPolicy.Plan(Leases.Select(l => l.Wanted), _users, _background, SystemInfo.OnBattery);

    private static void Loop()
    {
        while (true)
        {
            int? faultAt = null;
            Computer? computer = null;
            try
            {
                computer = new Computer();
                Session(computer);
            }
            catch (Exception ex)
            {
                Log.Error("Sensores pararam.", ex);
                lock (Gate)
                {
                    faultAt = _acquires;
                }
            }
            finally
            {
                try
                {
                    computer?.Close();
                }
                catch (Exception)
                {
                }
            }

            lock (Gate)
            {
                _readings = [];
                _summary = null;

                // Quem chegou durante o fechamento viu a thread viva: ela recomeça em vez de sair.
                if (!InUse || faultAt == _acquires)
                {
                    _thread = null;
                    return;
                }
            }
        }
    }

    /// <summary>Lê até ninguém precisar mais (ou dar erro).</summary>
    private static void Session(Computer computer)
    {
        (SensorScope Scope, TimeSpan Interval) plan;
        lock (Gate)
        {
            plan = Plan();
        }

        var applied = plan.Scope;
        new ComputerOptions(applied).ApplyTo(computer);
        computer.Open();
        Log.Info($"Sensores abertos ({computer.Hardware.Count} componentes, PawnIO: {PawnIoInstalled}).");
        TimeSpan? idleSince = null, lastRead = null;
        var clock = System.Diagnostics.Stopwatch.StartNew();
        while (true)
        {
            TimeSpan wait;
            lock (Gate)
            {
                if (InUse)
                {
                    idleSince = null;
                    plan = Plan();
                }
                else
                {
                    // Ninguém olhando: continua como estava por 15 s e aí desliga (não fica gastando CPU à toa).
                    idleSince ??= clock.Elapsed;
                    if (clock.Elapsed - idleSince > IdleTimeout)
                    {
                        return;
                    }
                }

                wait = lastRead is { } read && plan.Scope == applied ? plan.Interval - (clock.Elapsed - read) : TimeSpan.Zero;
                if (idleSince is { } since)
                {
                    var left = IdleTimeout - (clock.Elapsed - since) + TimeSpan.FromMilliseconds(1);
                    wait = wait < left ? wait : left;
                }
            }

            if (wait > TimeSpan.Zero)
            {
                // Acorda antes se os pedidos mudarem. O teto deixa a bateria ser conferida de vez em quando.
                Changed.WaitOne(wait < MaxWait ? wait : MaxWait);
                continue;
            }

            if (plan.Scope != applied)
            {
                new ComputerOptions(plan.Scope).ApplyTo(computer);
                applied = plan.Scope;
            }

            Read(computer);
            lastRead = clock.Elapsed;
            Updated?.Invoke();
        }
    }

    private static void Read(Computer computer)
    {
        var list = new List<SensorReading>(256);
        foreach (var hw in computer.Hardware)
        {
            Collect(hw, list);
        }

        _readings = list;
        _summary = Summarize(list);
        Volatile.Write(ref _readAt, DateTime.UtcNow.Ticks);
    }

    private static void Collect(IHardware hw, List<SensorReading> list)
    {
        try
        {
            hw.Update();
        }
        catch (Exception ex)
        {
            Log.Warn($"Sensor {hw.Name}: {ex.Message}");
            return;
        }

        foreach (var sub in hw.SubHardware)
        {
            Collect(sub, list);
        }

        foreach (var s in hw.Sensors)
        {
            if (s.Value is not { } value || float.IsNaN(value))
            {
                continue;
            }

            var kind = s.SensorType switch
            {
                SensorType.Temperature => SensorKind.Temperature,
                SensorType.Clock => SensorKind.Clock,
                SensorType.Load => SensorKind.Load,
                SensorType.Power => SensorKind.Power,
                SensorType.Fan => SensorKind.Fan,
                SensorType.Voltage => SensorKind.Voltage,
                SensorType.Data or SensorType.SmallData => SensorKind.Data,
                _ => SensorKind.Other,
            };
            if (kind == SensorKind.Other)
            {
                continue;
            }

            // SmallData vem em MB: padroniza em GB.
            var scale = s.SensorType == SensorType.SmallData ? 1f / 1024 : 1f;
            list.Add(new SensorReading(
                hw.Name,
                Friendly(hw.HardwareType),
                s.Name,
                kind,
                value * scale,
                (s.Min ?? value) * scale,
                (s.Max ?? value) * scale,
                s.Identifier.ToString()));
        }
    }

    private static string Friendly(HardwareType t) => t switch
    {
        HardwareType.Cpu => "Processador",
        HardwareType.GpuNvidia or HardwareType.GpuAmd or HardwareType.GpuIntel => "Placa de vídeo",
        HardwareType.Memory => "Memória",
        HardwareType.Motherboard or HardwareType.SuperIO => "Placa-mãe",
        HardwareType.Storage => "Disco",
        HardwareType.Battery => "Bateria",
        HardwareType.Cooler => "Refrigeração",
        _ => "Outros",
    };

    internal static SensorSummary Summarize(IReadOnlyList<SensorReading> r)
    {
        float? Find(string kindName, SensorKind kind, params string[] names)
        {
            foreach (var n in names)
            {
                var hit = r.FirstOrDefault(x => x.HardwareKind == kindName && x.Kind == kind && Usable(x) && x.Name.Equals(n, StringComparison.OrdinalIgnoreCase))
                    ?? r.FirstOrDefault(x => x.HardwareKind == kindName && x.Kind == kind && Usable(x) && x.Name.Contains(n, StringComparison.OrdinalIgnoreCase));
                if (hit is not null)
                {
                    return hit.Value;
                }
            }

            return null;
        }

        const string cpu = "Processador", gpu = "Placa de vídeo";
        var cpuClocks = r.Where(x => x.HardwareKind == cpu && x.Kind == SensorKind.Clock && x.Name.StartsWith("Core", StringComparison.OrdinalIgnoreCase) && x.Value > 0).Select(x => x.Value).ToList();

        // Com GPU integrada e dedicada, a dedicada (a que tem mais VRAM) é a que importa.
        var gpuName = r.Where(x => x.HardwareKind == gpu)
            .GroupBy(x => x.Hardware)
            .OrderByDescending(g => g.Where(x => x.Kind == SensorKind.Data && x.Name.Contains("Total", StringComparison.OrdinalIgnoreCase)).Select(x => x.Value).DefaultIfEmpty(0).Max())
            .ThenByDescending(g => g.Key.Contains("NVIDIA", StringComparison.OrdinalIgnoreCase) || g.Key.Contains("Radeon RX", StringComparison.OrdinalIgnoreCase))
            .Select(g => g.Key)
            .FirstOrDefault() ?? "";
        var gpuReadings = r.Where(x => x.Hardware == gpuName).ToList();
        float? G(SensorKind k, params string[] names) => Find2(gpuReadings, k, names);

        return new SensorSummary(
            Find(cpu, SensorKind.Temperature, "Core (Tctl/Tdie)", "CPU Package", "Core Average", "Tctl", "Package"),
            Find(cpu, SensorKind.Load, "CPU Total"),
            cpuClocks.Count > 0 ? cpuClocks.Average() : null,
            Find(cpu, SensorKind.Power, "Package", "CPU Package"),
            r.FirstOrDefault(x => x.HardwareKind == cpu)?.Hardware ?? "",
            G(SensorKind.Temperature, "GPU Core"),
            G(SensorKind.Temperature, "GPU Hot Spot", "Hot Spot"),
            G(SensorKind.Load, "GPU Core"),
            G(SensorKind.Clock, "GPU Core"),
            G(SensorKind.Clock, "GPU Memory"),
            G(SensorKind.Power, "GPU Package", "GPU Power", "GPU Core"),
            G(SensorKind.Data, "GPU Memory Used", "D3D Dedicated Memory Used"),
            G(SensorKind.Data, "GPU Memory Total"),
            gpuName,
            Find("Memória", SensorKind.Load, "Memory"));
    }

    /// <summary>Sem o driver, o LHM devolve 0 °C / 0 W / 0 MHz: isso é "sem leitura", não zero.</summary>
    private static bool Usable(SensorReading x) => x.Kind is SensorKind.Load or SensorKind.Data || x.Value > 0;

    private static float? Find2(List<SensorReading> r, SensorKind kind, string[] names)
    {
        foreach (var n in names)
        {
            var hit = r.FirstOrDefault(x => x.Kind == kind && Usable(x) && x.Name.Equals(n, StringComparison.OrdinalIgnoreCase))
                ?? r.FirstOrDefault(x => x.Kind == kind && Usable(x) && x.Name.Contains(n, StringComparison.OrdinalIgnoreCase));
            if (hit is not null)
            {
                return hit.Value;
            }
        }

        return null;
    }

    /// <summary>Onde o driver não serve ou não cabe ao Vapt decidir (ARM64, máquina virtual, PC de empresa), nem oferece.</summary>
    public static bool CanOfferPawnIo =>
        !PawnIoInstalled
        && System.Runtime.InteropServices.RuntimeInformation.OSArchitecture == System.Runtime.InteropServices.Architecture.X64
        && !DomainMachine.IsManaged
        && !DomainMachine.IsVirtual;

    // PawnIO.Setup 2.2.0
    private const string PawnIoHash = "1F519A22E47187F70A1379A48CA604981C4FCF694F4E65B734AAA74A9FBA3032";

    internal static bool IsOfficialPawnIo(Stream file) => Convert.ToHexString(System.Security.Cryptography.SHA256.HashData(file)) == PawnIoHash;

    /// <summary>
    /// Instala o PawnIO em silêncio pelo instalador oficial que vem junto com o Vapt
    /// (PawnIO_setup.exe -install -silent). Pede administrador (UAC) se o Vapt não estiver elevado.
    /// O arquivo é conferido antes de executar.
    /// </summary>
    public static async Task<bool> InstallPawnIoAsync()
    {
        var setup = Path.Combine(AppContext.BaseDirectory, "PawnIO_setup.exe");
        if (File.Exists(setup))
        {
            try
            {
                // O arquivo fica aberto até o fim: o que foi conferido é o que executa.
                using var file = new FileStream(setup, FileMode.Open, FileAccess.Read, FileShare.Read);
                if (!IsOfficialPawnIo(file))
                {
                    Log.Error("PawnIO: o instalador não é o original; não foi executado.");
                    return false;
                }

                using var p = System.Diagnostics.Process.Start(new System.Diagnostics.ProcessStartInfo(setup, "-install -silent")
                {
                    UseShellExecute = true,
                    Verb = "runas",
                    WindowStyle = System.Diagnostics.ProcessWindowStyle.Hidden,
                });
                if (p is null)
                {
                    return PawnIoInstalled;
                }

                await p.WaitForExitAsync();
                Log.Info($"PawnIO: instalador código {p.ExitCode}");
                return p.ExitCode is 0 or 3010 || PawnIoInstalled; // 3010 = instalado, reiniciar depois
            }
            catch (System.ComponentModel.Win32Exception ex)
            {
                Log.Info($"PawnIO: instalação cancelada ({ex.Message})"); // UAC recusado
                return false;
            }
        }

        // Sem o instalador conferido ao lado do exe, não baixa outro por conta própria.
        return false;
    }
}
