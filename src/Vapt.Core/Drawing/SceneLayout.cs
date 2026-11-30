using Vapt.Core.Hardware;

namespace Vapt.Core.Drawing;

/// <summary>
/// Monta o desenho a partir das peças. As posições saem das quantidades, e o que passa do limite
/// vira "+N". É esquemático: mostra como as peças se ligam, não onde estão de verdade.
/// </summary>
public static class SceneLayout
{
    public const int MaxGpus = 3, MaxInside = 4, MaxOutside = 4, MaxSlots = 8, MaxCpus = 2;

    public static Scene Build(Inventory i) => i.Kind is MachineKind.Laptop or MachineKind.Virtual or MachineKind.Soc ? Closed(i) : Desktop(i);

    private sealed class Draft
    {
        public Pen Board { get; } = new();

        public Pen Cables { get; } = new();

        public List<ScenePart> Parts { get; } = [];

        public List<string> Overflow { get; } = [];

        public void Add(string id, Pen pen, PointD anchor, LabelSide side, int delay, MotionRole role = MotionRole.OnBoard, double slide = 0) =>
            Parts.Add(new ScenePart(id, pen.Bounds, anchor, side, role, delay, slide, pen.Shapes, pen.Fans));

        public void More(int hidden, string one, string many)
        {
            if (hidden > 0)
            {
                Overflow.Add($"+{hidden} {(hidden == 1 ? one : many)}");
            }
        }

        public Scene Finish()
        {
            var bounds = Parts.Select(p => p.Box).Aggregate(Board.Bounds, (a, b) => a.Union(b));
            if (Cables.Shapes.Count > 0)
            {
                bounds = bounds.Union(Cables.Bounds);
            }

            return new Scene(bounds, Board.Shapes, Cables.Shapes, Parts, Overflow);
        }
    }

    private static Scene Desktop(Inventory i)
    {
        const double bx = 260, by = 60, bw = 360, bh = 440;
        var d = new Draft();
        var gpus = i.Gpus.Take(MaxGpus).ToList();
        var inside = i.Drives.Where(x => x.Inside).Take(MaxInside).ToList();
        var outside = i.Drives.Where(x => !x.Inside).Take(MaxOutside).ToList();
        d.More(i.Gpus.Count - gpus.Count, "placa", "placas");
        d.More(i.Drives.Count - inside.Count - outside.Count, "disco", "discos");

        // Placa-mãe.
        var b = d.Board;
        b.Rect(Ink.Main, bx, by, bw, bh, 5, true);
        foreach (var (x, y) in new[] { (14.0, 14.0), (bw - 14, 14.0), (14.0, bh - 14), (bw - 14, bh - 14) })
        {
            b.Circle(Ink.Secondary, bx + x, by + y, 5);
        }

        b.Rect(Ink.Secondary, bx + 18, by + 40, 24, 150, 2);
        b.Rect(Ink.Secondary, bx + 100, by + 14, 130, 16, 2);
        b.Rect(Ink.Secondary, bx + 270, by + 372, 40, 40, 3);
        double[] pcieY = [385, 470, 486];
        for (var p = 0; p < Math.Max(2, gpus.Count); p++)
        {
            b.Rect(Ink.Secondary, 285, pcieY[p], p == 2 ? 180 : 200, 9, 2);
        }

        for (var p = 0; p < 4; p++)
        {
            b.Rect(Ink.Secondary, bx + bw - 44, by + 248 + (p * 18), 14, 10, 1.5);
        }

        // Processador(es).
        var cpus = i.Cpus.Take(MaxCpus).ToList();
        var s = cpus.Count > 1 ? 58.0 : 92.0;
        for (var k = 0; k < cpus.Count; k++)
        {
            double x = cpus.Count > 1 ? 368 : 350, y = cpus.Count > 1 ? 100 + (k * 100) : 125;
            var pen = new Pen();
            PartShapes.Socket(pen, x, y, s, cpus[k].Socket, cpus[k].IntegratedGpu is not null);
            d.Add(cpus[k].Id, pen, new PointD(pen.Bounds.X, y + (s / 2)), LabelSide.Left, 120 + (k * 20));
        }

        for (var k = 0; k < 6; k++)
        {
            var x = 364 + (k * 11.0);
            b.Line(Ink.Divider, (x, 262), (x, 280 + (k * 2)));
        }

        Ram(i.Ram, d, bx + 250, by + 36);

        // SSDs na placa.
        double[] rows = [300, 404, 342, 440];
        for (var k = 0; k < inside.Count; k++)
        {
            var pen = new Pen();
            PartShapes.Nvme(pen, 335, rows[k], 130, 22);
            d.Add(inside[k].Id, pen, new PointD(335, rows[k] + 11), LabelSide.Left, 200 + (k * 20));
        }

        // Discos de fora, cada um com o seu cabo até a placa.
        var f = outside.Count > 2 ? 0.7 : 1;
        double dy = by;
        for (var k = 0; k < outside.Count; k++)
        {
            var hdd = outside[k].Kind == DriveKind.Hdd;
            double w = (hdd ? 104 : 76) * f, h = (hdd ? 150 : 108) * f, x = bx + bw + 70;
            var pen = new Pen();
            if (hdd)
            {
                PartShapes.Hdd(pen, x, dy, w, h);
            }
            else
            {
                PartShapes.SataSsd(pen, x, dy, w, h);
            }

            double px = bx + bw - 30, py = by + 253 + (k * 18), cy = dy + h - 14;
            d.Cables.Curve(Ink.Assembly, x, cy, x - 40, cy, px + 34, py, px, py);
            d.Add(outside[k].Id, pen, new PointD(x + w, dy + (h * 0.3)), LabelSide.Right, 220 + (k * 20));
            dy += h + (outside.Count > 2 ? 24 : 40);
        }

        // Placas de vídeo, fora do encaixe (vista explodida).
        var gy = by + bh + 64;
        for (var k = 0; k < gpus.Count; k++)
        {
            var x = 250 + (k * 10.0);
            var pen = new Pen();
            var (p0, p1) = PartShapes.GpuCard(pen, x, gy, gpus[k].FansDrawn);
            d.Cables.Line(Ink.Assembly, (p0.X, p0.Y), (300 + (k * 8), pcieY[k] + 9));
            d.Cables.Line(Ink.Assembly, (p1.X, p1.Y), (440 + (k * 8), pcieY[k] + 9));
            var h = PartShapes.Card(gpus[k].FansDrawn).H;
            d.Add(gpus[k].Id, pen, new PointD(pen.Bounds.X, gy + (h / 2)), LabelSide.Left, 120 + (k * 60), MotionRole.Gpu, pcieY[k] - gy);
            gy += h + 46;
        }

        return d.Finish();
    }

    private static void Ram(RamPart ram, Draft d, double x, double y)
    {
        var pen = new Pen();
        if (ram.Soldered && ram.Sticks.Count == 0)
        {
            // Quatro chips num quadrado: cabem no lugar dos encaixes.
            for (var k = 0; k < 4; k++)
            {
                pen.Rect(Ink.Main, x + (k % 2 * 40), y + 30 + (k / 2 * 34), 30, 22, 1.5, true);
                pen.Line(Ink.Divider, (x + 5 + (k % 2 * 40), y + 41 + (k / 2 * 34)), (x + 25 + (k % 2 * 40), y + 41 + (k / 2 * 34)));
            }
        }
        else
        {
            var (n, filled) = Slots(ram);
            PartShapes.Dimms(pen, x, y, Math.Min(22, 100.0 / n), 170, n, filled);
        }

        d.Add(ram.Id, pen, new PointD(pen.Bounds.X + (pen.Bounds.W / 2), pen.Bounds.Y), LabelSide.Top, 170);
    }

    /// <summary>Quantos encaixes desenhar e quais têm pente. Sem saber a posição, os pentes ficam juntos à esquerda.</summary>
    internal static (int Count, HashSet<int> Filled) Slots(RamPart ram)
    {
        var n = Math.Clamp(ram.Slots ?? ram.Sticks.Count, 1, MaxSlots);
        var filled = ram.Sticks.Select((s, i) => s.Slot ?? i).Where(p => p < n).ToHashSet();
        if (filled.Count < Math.Min(n, ram.Sticks.Count))
        {
            filled = Enumerable.Range(0, Math.Min(n, ram.Sticks.Count)).ToHashSet();
        }

        return (n, filled);
    }

    /// <summary>Notebook, máquina virtual e SoC: uma caixa vista de cima, com tudo dentro.</summary>
    private static Scene Closed(Inventory i)
    {
        const double x0 = 150, y0 = 70, w = 620;
        var d = new Draft();
        var battery = i.Battery is not null;
        var h = battery ? 410.0 : 270.0;
        var b = d.Board;
        b.Rect(Ink.Main, x0, y0, w, h, 20, true);
        if (i.Kind != MachineKind.Virtual)
        {
            b.Line(Ink.Secondary, (x0 + 30, y0), (x0 + 30, y0 - 8), (x0 + w - 30, y0 - 8), (x0 + w - 30, y0));
        }

        var gpu = i.Kind == MachineKind.Laptop ? i.Gpus.FirstOrDefault() : null;
        d.More(i.Gpus.Count - (gpu is null ? 0 : 1), "placa", "placas");

        // Ventoinhas do notebook: duas com placa dedicada, uma sem. São parte da carcaça, não dizem quantas o PC tem.
        if (i.Kind == MachineKind.Laptop)
        {
            (double X, double Y)[] fans = gpu is null ? [(x0 + w - 100, y0 + 120)] : [(x0 + 100, y0 + 120), (x0 + w - 100, y0 + 120)];
            foreach (var (fx, fy) in fans)
            {
                b.Rect(Ink.Secondary, fx - 58, fy - 54, 112, 108, 12);
                PartShapes.Fan(b, fx - 2, fy, 42);
                b.Raw(Ink.Secondary, b.Fans[^1].BladesData);
                var left = fx < x0 + 300;
                b.Curve(Ink.Secondary, fx + (left ? 54 : -58), fy - 40, x0 + (left ? 190 : 480), y0 + 34, x0 + (left ? 230 : 420), y0 + 34, x0 + 276, y0 + 62);
            }
        }

        var cpu = i.Cpus[0];
        var chip = new Pen();
        if (i.Kind == MachineKind.Soc)
        {
            PartShapes.Soc(chip, x0 + 220, y0 + 50, 92);
        }
        else
        {
            PartShapes.Chip(chip, x0 + 250, y0 + 66, 56, cpu.IntegratedGpu is not null);
        }

        d.Add(cpu.Id, chip, new PointD(chip.Bounds.X + (chip.Bounds.W / 2), chip.Bounds.Y), LabelSide.Top, 120);

        if (gpu is not null)
        {
            var g = new Pen();
            double gx = x0 + 350, gy = y0 + 62;
            g.Rect(Ink.Main, gx, gy, 70, 62, 3, true).Rect(Ink.Secondary, gx + 14, gy + 12, 42, 38, 2);
            foreach (var (ax, ay) in new[] { (-16.0, 6.0), (-16.0, 34.0), (74.0, 6.0), (74.0, 34.0) })
            {
                g.Rect(Ink.Secondary, gx + ax, gy + ay, 12, 20, 1.5);
            }

            d.Add(gpu.Id, g, new PointD(gx + 35, gy), LabelSide.Top, 140);
        }

        var ram = new Pen();
        if (i.Ram.Sticks.Count == 0)
        {
            PartShapes.SolderedRam(ram, x0 + 214, y0 + 168);
        }
        else
        {
            var (n, filled) = Slots(i.Ram);
            n = Math.Min(n, 2);
            if (filled.Count(f => f < n) == 0)
            {
                filled.Add(0);
            }

            PartShapes.SoDimms(ram, x0 + 210, y0 + 164, 150, n, filled);
        }

        d.Add(i.Ram.Id, ram, new PointD(ram.Bounds.X, ram.Bounds.Y + (ram.Bounds.H / 2)), LabelSide.Left, 170);

        var drives = i.Drives.Take(2).ToList();
        d.More(i.Drives.Count - drives.Count, "disco", "discos");
        for (var k = 0; k < drives.Count; k++)
        {
            var pen = new Pen();
            var y = y0 + 168 + (k * 36.0);
            PartShapes.Nvme(pen, x0 + 400, y, 120, 20);
            d.Add(drives[k].Id, pen, new PointD(pen.Bounds.Right, y + 10), LabelSide.Right, 200 + (k * 20));
        }

        if (i.Battery is { } bat)
        {
            var pen = new Pen();
            double bxx = x0 + 70, byy = y0 + 258, bw = w - 140, bh = 120;
            pen.Rect(Ink.Main, bxx, byy, bw, bh, 8, true);
            for (var k = 1; k < 4; k++)
            {
                pen.Line(Ink.Divider, (bxx + (bw * k / 4), byy + 8), (bxx + (bw * k / 4), byy + bh - 8));
            }

            d.Add(bat.Id, pen, new PointD(bxx + bw, byy + (bh / 2)), LabelSide.Right, 260);
        }

        return d.Finish();
    }
}
