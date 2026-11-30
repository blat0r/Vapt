using Vapt.Core.Hardware;

namespace Vapt.Core.Home;

/// <summary>Problemas das peças. Todo âmbar do desenho sai daqui (ou do check-up) e tem a sua linha.</summary>
public static class PartFindings
{
    public static IReadOnlyList<Finding> From(Inventory i, IReadOnlyDictionary<string, PartReading> readings)
    {
        var list = new List<Finding>();
        if (i.Kind == MachineKind.Virtual || i.IsGeneric)
        {
            return list;
        }

        foreach (var d in i.Drives)
        {
            var kind = d.Kind == DriveKind.Hdd ? "HD" : "SSD";
            var name = d.Letters.Count > 0 ? $"{kind} {InventoryRules.Join(d.Letters)}" : $"{kind} {d.Model}";
            if (d.HealthStatus is 1 or 2)
            {
                list.Add(new Finding
                {
                    Id = "health-" + d.Id,
                    Title = $"{name.TrimEnd(':')}: começando a falhar",
                    Detail = "Ele pode durar meses ou parar amanhã. Copie para outro lugar as fotos e documentos que estão nele.",
                    Glyph = "",
                    Level = FindingLevel.Important,
                    Weight = 15,
                    Page = "system",
                    FixLabel = "Ver o disco",
                    PartId = d.Id,
                    Word = "falhando",
                });
            }

            // O disco do sistema já tem a linha própria no check-up.
            if (!IsSystem(d) && readings.TryGetValue(d.Id, out var r) && r is { Free: { } free, Total: > 0 and var total } && free < total * 0.15)
            {
                list.Add(new Finding
                {
                    Id = "full-" + d.Id,
                    Title = $"Disco {InventoryRules.Join(d.Letters)} quase cheio",
                    Detail = $"Restam {Fmt.SizeText(free)} de {Fmt.SizeText(total)}. Veja no mapa o que ocupa mais.",
                    Glyph = "",
                    Weight = 5,
                    Page = "disk",
                    FixLabel = "Ver o mapa",
                    PartId = d.Id,
                    Word = "cheio",
                });
            }
        }

        foreach (var (id, gpu) in i.Cpus.Select(c => (c.Id, false)).Concat(i.Gpus.Select(g => (g.Id, true))))
        {
            if (readings.TryGetValue(id, out var r) && r.Hot)
            {
                list.Add(new Finding
                {
                    Id = "hot-" + id,
                    Title = gpu ? "A placa de vídeo está esquentando demais" : "O processador está esquentando demais",
                    Detail = "Já está perdendo desempenho para se proteger. Não vai queimar, mas limpe a poeira e confira se o ar está circulando.",
                    Glyph = "",
                    Level = FindingLevel.Important,
                    Page = "sensors",
                    FixLabel = "Ver sensores",
                    PartId = id,
                    Word = "muito quente",
                });
            }
        }

        if (i.Ram is { Mts: > 0, Soldered: false } ram && (i.Kind is MachineKind.Desktop or MachineKind.Compact) && ram.RatedMts > ram.Mts + 100)
        {
            list.Add(new Finding
            {
                Id = "xmp",
                Title = "A memória está mais lenta do que poderia",
                Detail = $"Ela roda a {ram.Mts} em vez de {ram.RatedMts}. Para mudar, é preciso entrar na configuração da placa-mãe ao ligar o PC. Peça ajuda a quem montou o PC se não souber.",
                Glyph = "",
                Page = "system",
                FixLabel = "Ver",
                PartId = ram.Id,
            });
        }

        if (PartTexts.BatteryHealth(i.Battery) is { } health and < 80)
        {
            list.Add(new Finding
            {
                Id = "battery",
                Title = "A bateria está gasta",
                Detail = $"Ela segura {health}% do que segurava nova, então dura menos fora da tomada.",
                Glyph = "",
                Page = "system",
                FixLabel = "Ver",
                PartId = "battery",
                Word = "gasta",
            });
        }

        // Informação, não problema: não baixa a nota.
        foreach (var g in i.Gpus.Where(g => !g.HasMonitor && !g.Laptop && i.Gpus.Count > 1))
        {
            list.Add(new Finding
            {
                Id = "nomonitor-" + g.Id,
                Title = $"A {g.Name} está sem monitor ligado",
                Detail = "Se você não usa, não faz mal.",
                Glyph = "",
                Level = FindingLevel.Info,
                PartId = g.Id,
            });
        }

        if (i.Ram is { Soldered: true, Sticks.Count: 0 })
        {
            list.Add(new Finding
            {
                Id = "soldered",
                Title = "Memória soldada na placa",
                Detail = "Não dá para aumentar. Fechar programas e abas é o que ajuda.",
                Glyph = "",
                Level = FindingLevel.Info,
                PartId = i.Ram.Id,
            });
        }

        return list;
    }

    public static bool IsSystem(DrivePart d) => d.Letters.Contains(Path.GetPathRoot(Environment.SystemDirectory)![..2], StringComparer.OrdinalIgnoreCase);

    /// <summary>Junta o check-up com as peças, sem linha repetida. O achado do disco do sistema aponta para a peça dele.</summary>
    public static IReadOnlyList<Finding> Merge(IReadOnlyList<Finding> checkup, IReadOnlyList<Finding> parts, Inventory? i)
    {
        foreach (var f in checkup.Where(f => f.Id == "disk"))
        {
            f.PartId = i?.Drives.FirstOrDefault(IsSystem)?.Id;
            f.Word = "cheio";
        }

        return checkup.Concat(parts).DistinctBy(f => f.Id).OrderBy(f => f.Level).ThenByDescending(f => f.Weight).ToList();
    }
}
