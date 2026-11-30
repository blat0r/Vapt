using Vapt.Core.Hardware;

namespace Vapt.Core.Home;

public sealed record PartLabel(string PartId, string Name, string Value, string Unit, string Caption, string? Warning, string AccessibleName);

public sealed record SheetRow(string Label, string Value, bool Warning = false);

public sealed record PartSheet(string Title, string Model, IReadOnlyList<SheetRow> Rows, string? Note, IReadOnlyList<(string Label, string Tag)> Actions);

/// <summary>Os textos de cada peça: rótulo no desenho, cartão do mouse e ficha.</summary>
public static class PartTexts
{
    private const string None = "—";

    /// <summary>Na ordem do foco: processador, vídeo, memória, discos, bateria.</summary>
    public static IReadOnlyList<string> Order(Inventory i) =>
    [
        .. i.Cpus.Select(c => c.Id),
        .. i.Gpus.Select(g => g.Id),
        i.Ram.Id,
        .. i.Drives.Select(d => d.Id),
        .. i.Battery is { } b ? new[] { b.Id } : [],
    ];

    public static PartLabel Label(string id, Inventory i, IReadOnlyDictionary<string, PartReading> readings, IReadOnlyList<Finding> findings)
    {
        var r = readings.TryGetValue(id, out var found) ? found : new PartReading();
        var warning = findings.Where(f => f.PartId == id && f.Word is not null).Select(f => f.Word).FirstOrDefault();
        string value = None, unit = "", caption = "", spoken;
        if (i.Cpus.FirstOrDefault(c => c.Id == id) is { } cpu)
        {
            (value, unit, caption) = r.Temp is { } t
                ? (Fmt.Number(t), "°C", $"{ReadingRules.Word(ReadingRules.HeatOf(t, false))} · {Short(cpu.Name)}")
                : r.Load is { } l ? (Fmt.Number(l), "% de uso", Short(cpu.Name)) : (None, "", Short(cpu.Name));
            spoken = r.Temp is { } s ? $"{Fmt.Number(s)} graus" : r.Load is { } p ? $"{Fmt.Number(p)} por cento de uso" : "sem leitura";
            spoken += warning is null && r.Temp is { } h ? ", " + ReadingRules.Word(ReadingRules.HeatOf(h, false)) : "";
        }
        else if (i.Gpus.FirstOrDefault(g => g.Id == id) is { } gpu)
        {
            (value, unit, caption) = r.Temp is { } t
                ? (Fmt.Number(t), "°C", $"{ReadingRules.Word(ReadingRules.HeatOf(t, true))} · {Short(gpu.Name)}")
                : (None, "", r.State ?? Short(gpu.Name));
            spoken = r.State ?? (r.Temp is { } s ? $"{Fmt.Number(s)} graus" + (warning is null ? ", " + ReadingRules.Word(ReadingRules.HeatOf(s, true)) : "") : "sem leitura");
        }
        else if (id == i.Ram.Id)
        {
            if (r.Used is { } used && r.Total is > 0 and var total)
            {
                (value, unit) = Fmt.Size(used);
                unit += $" de {Fmt.SizeText(Installed(i, total))}";
            }

            caption = string.Join(" · ", new[] { i.Ram.Type, i.Kind != MachineKind.Virtual && i.Ram.Soldered && i.Ram.Sticks.Count == 0 ? "soldada" : "" }.Where(x => x.Length > 0));
            spoken = value == None ? "sem leitura" : $"{value} {unit} em uso";
        }
        else if (i.Drives.FirstOrDefault(d => d.Id == id) is { } drive)
        {
            if (drive.Letters.Count == 0)
            {
                caption = "sem letra (não formatado ou de outro sistema)";
                (value, unit) = Fmt.Size(drive.Size);
            }
            else
            {
                if (r.Free is { } free)
                {
                    (value, unit) = Fmt.Size(free);
                    unit += " livres";
                }

                caption = $"{KindName(drive.Kind)} · {Fmt.SizeText(drive.Size)}";
            }

            spoken = value == None ? "sem leitura" : $"{value} {unit}";
        }
        else
        {
            (value, unit) = r.Load is { } l ? (Fmt.Number(l), "% de carga") : (None, "");
            caption = BatteryHealth(i.Battery) is { } h ? $"segura {h}% do que segurava nova" : r.State ?? "";
            spoken = value == None ? "sem leitura" : $"{value}{unit}";
        }

        var name = Name(id, i);
        return new PartLabel(id, name, value, unit, caption, warning, $"{name}, {spoken}" + (warning is null ? "" : $", aviso: {warning}"));
    }

    public static string Name(string id, Inventory i)
    {
        if (i.Cpus.Any(c => c.Id == id))
        {
            return i.Cpus.Count > 1 ? $"Processador {Index(i.Cpus.Select(c => c.Id), id)}" : "Processador";
        }

        if (i.Gpus.Any(g => g.Id == id))
        {
            return i.Gpus.Count > 1 ? $"Placa de vídeo {Index(i.Gpus.Select(g => g.Id), id)}" : "Placa de vídeo";
        }

        return id == i.Ram.Id ? "Memória"
            : i.Drives.FirstOrDefault(d => d.Id == id) is { } d ? d.Letters.Count == 0 ? "Disco sem letra" : "Disco " + InventoryRules.Join(d.Letters)
            : "Bateria";
    }

    /// <summary>Saúde da bateria em %, no máximo 100. Nulo se o fabricante não informa.</summary>
    public static int? BatteryHealth(BatteryPart? b) => b is { DesignMWh: > 0, FullMWh: > 0 } ? (int)Math.Min(100, Math.Round(b.FullMWh.Value * 100.0 / b.DesignMWh.Value)) : null;

    /// <summary>As 4 ou 5 leituras do cartão do mouse.</summary>
    public static IReadOnlyList<SheetRow> Hover(string id, Inventory i, IReadOnlyDictionary<string, PartReading> readings, IReadOnlyList<Finding> findings) =>
        Sheet(id, i, readings, findings).Rows.Take(5).ToList();

    public static PartSheet Sheet(string id, Inventory i, IReadOnlyDictionary<string, PartReading> readings, IReadOnlyList<Finding> findings)
    {
        var r = readings.TryGetValue(id, out var found) ? found : new PartReading();
        var rows = new List<SheetRow>();
        string model = "";
        string? note = findings.FirstOrDefault(f => f.PartId == id)?.Detail;
        var actions = new List<(string, string)>();
        string Pct(double? v) => v is { } p ? $"{Fmt.Number(p)}%" : None;
        if (i.Cpus.FirstOrDefault(c => c.Id == id) is { } cpu)
        {
            model = cpu.Cores > 0 ? $"{cpu.Name}, {cpu.Cores} núcleos, {cpu.Threads} threads" : cpu.Name;
            rows.Add(new("Temperatura", r.NeedsPermission && r.Temp is null ? "precisa de permissão" : Fmt.Temp(r.Temp, false), r.Hot));
            rows.Add(new("Uso", Pct(r.Load)));
            rows.Add(new("Clock médio", r.ClockMHz is { } mhz ? $"{Fmt.Number(mhz / 1000, 1)} GHz" : None));
            rows.Add(new("Consumo", r.PowerW is { } w ? $"{Fmt.Number(w)} W" : None));
            if (cpu.IntegratedGpu is { } igpu)
            {
                rows.Add(new("Vídeo integrado", igpu));
            }

            actions.Add(("Benchmark", "bench"));
            actions.Add(("Teste de estabilidade (leva uns minutos e esquenta o PC)", "stress"));
        }
        else if (i.Gpus.FirstOrDefault(g => g.Id == id) is { } gpu)
        {
            model = gpu.Name + (gpu.Laptop ? ", resfriada pelas ventoinhas do notebook" : "");
            rows.Add(new("Temperatura", r.State ?? Fmt.Temp(r.Temp, true), r.Hot));
            rows.Add(new("Uso", Pct(r.Load)));
            rows.Add(new("Consumo", r.PowerW is { } w ? $"{Fmt.Number(w)}{(r.PowerLimitW is { } l ? $" de {Fmt.Number(l)}" : "")} W" : None));
            rows.Add(new("Memória da placa de vídeo", r is { Used: { } u, Total: { } t } ? $"{Fmt.SizeText(u)} de {Fmt.SizeText(t)}" : gpu.DedicatedBytes > 0 ? Fmt.SizeText(gpu.DedicatedBytes) : None));
            rows.Add(new("Clock", r.ClockMHz is { } mhz ? $"{Fmt.Number(mhz)} MHz" : None));
            if (r.HotSpot is { } hot)
            {
                rows.Add(new("Ponto mais quente", $"{Fmt.Number(hot)} °C"));
            }

            for (var f = 0; f < r.Fans.Count; f++)
            {
                rows.Add(new($"Ventoinha {f + 1}", ReadingRules.FanText(r.Fans[f], r.Temp)));
            }

            actions.Add(("Benchmark", "bench"));
            actions.Add(("Overlay de FPS", "overlay"));
        }
        else if (id == i.Ram.Id)
        {
            var ram = i.Ram;
            model = string.Join(", ", new[] { ram.Bytes > 0 ? Fmt.SizeText(ram.Bytes) : "", ram.Type, ram.Mts > 0 ? $"{Fmt.Number(ram.Mts)} MT/s" : "" }.Where(s => s.Length > 0));
            rows.Add(new("Em uso", r is { Used: { } u, Total: > 0 and var t } ? $"{Fmt.SizeText(u)} de {Fmt.SizeText(Installed(i, t))}" : None));
            rows.Add(new("Uso", Pct(r.Load)));
            if (ram.Soldered && ram.Sticks.Count == 0)
            {
                rows.Add(new("Pentes", "soldada na placa"));
                note ??= "A memória é soldada na placa: não dá para aumentar. Fechar programas e abas é o que ajuda.";
            }
            else
            {
                rows.Add(new("Encaixes", ram.Slots is { } n ? $"{ram.Sticks.Count} de {n} ocupados" : $"{ram.Sticks.Count} ocupados, livres: não deu para saber"));
                foreach (var s in ram.Sticks)
                {
                    rows.Add(new(s.Slot is { } k ? $"Encaixe {k + 1}" : "Pente", $"{s.Maker} {Fmt.SizeText(s.Bytes)}".Trim()));
                }
            }

            if (ram.RatedMts > ram.Mts && ram.Mts > 0)
            {
                rows.Add(new("Velocidade total da memória", $"aguenta {Fmt.Number(ram.RatedMts)} MT/s"));
            }

            actions.Add(("Memória guardada", "memory"));
            actions.Add(("O que abre com o Windows", "startup"));
        }
        else if (i.Drives.FirstOrDefault(d => d.Id == id) is { } drive)
        {
            model = $"{drive.Model}, {KindLong(drive.Kind)}";
            rows.Add(new("Livre", drive.Letters.Count == 0 ? "sem letra" : r is { Free: { } f, Total: { } t } ? $"{Fmt.SizeText(f)} de {Fmt.SizeText(t)}" : None, r is { Free: { } f2, Total: > 0 and var t2 } && f2 < t2 * 0.15));
            rows.Add(new("Saúde", drive.HealthStatus switch { 0 => "boa", 1 => "atenção", 2 => "falhando", _ => "não informada" }, drive.HealthStatus is 1 or 2));
            rows.Add(new("Tamanho", Fmt.SizeText(drive.Size)));
            rows.Add(new("Tipo", KindName(drive.Kind)));
            if (drive.Kind == DriveKind.SsdUnknown)
            {
                note ??= "O Windows não informa o tipo. Em PCs Intel, a saúde costuma ficar escondida pelo RST/VMD.";
            }

            if (drive.Letters.Count > 0)
            {
                actions.Add(("Abrir no mapa do disco", "disk"));
            }

            actions.Add(("Temperatura e desgaste", "system"));
        }
        else
        {
            model = r.State ?? "";
            rows.Add(new("Carga", r.Load is { } l ? $"{Fmt.Number(l)}% de carga" : None));
            rows.Add(new("Saúde", BatteryHealth(i.Battery) is { } h ? $"segura {h}% do que segurava nova" : "não informada", BatteryHealth(i.Battery) is < 80));
            rows.Add(new("Ciclos de carga", i.Battery?.Cycles is { } c ? Fmt.Number(c) : "não informado"));
            rows.Add(new("Agora", r.State ?? None));
        }

        var live = i.Cpus.Any(c => c.Id == id) || i.Gpus.Any(g => g.Id == id);
        actions.Add(("Ver tudo em Hardware ›", live ? "sensors" : "system"));
        return new PartSheet(Name(id, i), model, rows, note, actions);
    }

    /// <summary>Uma linha com as peças principais, embaixo do título do Início.</summary>
    public static string Summary(Inventory i)
    {
        var parts = new List<string>();
        if (i.Cpus.FirstOrDefault()?.Name is { Length: > 0 } cpu)
        {
            parts.Add(Short(cpu));
        }

        parts.AddRange(i.Gpus.Take(2).Select(g => Short(g.Name)));
        if (i.Gpus.Count == 0 && i.Cpus.FirstOrDefault()?.IntegratedGpu is { } igpu)
        {
            parts.Add(igpu);
        }

        if (i.Ram.Bytes > 0)
        {
            parts.Add($"{Fmt.SizeText(i.Ram.Bytes)} de memória");
        }

        if (i.Drives.Count > 0)
        {
            parts.Add(i.Drives.Count == 1 ? "1 disco" : $"{i.Drives.Count} discos");
        }

        return string.Join(" · ", parts);
    }

    /// <summary>Sem o fabricante: a linha do produto já diz de quem é.</summary>
    internal static string Short(string name)
    {
        foreach (var maker in new[] { "NVIDIA ", "AMD ", "Intel Core ", "Intel " })
        {
            if (name.StartsWith(maker, StringComparison.OrdinalIgnoreCase) && name.Length > maker.Length)
            {
                return (maker == "Intel Core " ? "Core " : "") + name[maker.Length..].Replace(" Laptop GPU", " Laptop");
            }
        }

        return name;
    }

    private static int Index(IEnumerable<string> ids, string id) => ids.ToList().IndexOf(id) + 1;

    // O Windows mostra um pouco menos que os pentes têm (parte vai para o vídeo integrado).
    private static long Installed(Inventory i, long visible) => i.Ram.Bytes >= visible ? i.Ram.Bytes : visible;

    public static string KindName(DriveKind k) => k switch { DriveKind.Nvme => "SSD rápido", DriveKind.SataSsd => "SSD", DriveKind.Hdd => "HD", _ => "SSD (tipo não informado)" };

    private static string KindLong(DriveKind k) => k switch { DriveKind.Nvme => "SSD rápido no encaixe M.2", DriveKind.SataSsd => "SSD ligado por cabo", DriveKind.Hdd => "HD (disco antigo, mais lento)", _ => "SSD (tipo não informado)" };
}
