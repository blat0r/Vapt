using Vapt.Core.Hardware;

namespace Vapt.Core.Drawing;

/// <summary>O desenho de cada peça, no traço do "Manual técnico" (medidas do mockup v8).</summary>
internal static class PartShapes
{
    /// <summary>Placa por número de ventoinhas: comprimento e altura em mm, e quantos slots ocupa.</summary>
    private static readonly Dictionary<int, (double Length, double Height, double Slots)> CardSize = new()
    {
        [1] = (172, 112, 1.9),
        [2] = (242, 118, 2.2),
        [3] = (305, 128, 2.8),
    };

    private const double CardScale = 1.35;

    public static SizeD Card(int fans)
    {
        var (l, h, _) = CardSize[Math.Clamp(fans, 1, 3)];
        return new SizeD(l * CardScale, h * CardScale * 0.55);
    }

    /// <summary>Placa de vídeo em perspectiva leve. Devolve onde ficam as pontas do conector.</summary>
    public static (PointD Pin0, PointD Pin1) GpuCard(Pen g, double x, double y, int fans)
    {
        fans = Math.Clamp(fans, 1, 3);
        var slots = CardSize[fans].Slots;
        var (l, h) = Card(fans);
        double dx = 5.5 * slots, dy = -3.2 * slots;
        g.Polygon(Ink.Main, true, (x, y), (x + dx, y + dy), (x + l + dx, y + dy), (x + l, y));
        for (double i = 18; i < l - 6; i += 7)
        {
            g.Line(Ink.Secondary, (x + i + 2, y - 1), (x + i + dx - 2, y + dy + 1));
        }

        g.Polygon(Ink.Main, true, (x + l, y), (x + l + dx, y + dy), (x + l + dx, y + h + dy), (x + l, y + h));
        g.Rect(Ink.Main, x, y, l, h, 5, true);
        g.Rect(Ink.Main, x - 9, y - 6, 6, h + 14, 1.5, true);
        double a = x + (l * 0.16), b = x + (l * 0.52);
        g.Line(Ink.Gold, (a, y + h), (a, y + h + 7), (b, y + h + 7), (b, y + h));
        for (var i = a + 3; i < b - 2; i += 4)
        {
            g.Line(Ink.Gold, (i, y + h + 1.5), (i, y + h + 5.5));
        }

        var r = Math.Min(h * 0.43, ((l - 40) / fans / 2) - 8);
        for (var i = 0; i < fans; i++)
        {
            Fan(g, x + 20 + ((l - 40) * (i + 0.5) / fans), y + (h / 2), r);
        }

        return (new PointD(a, y + h + 7), new PointD(b, y + h + 7));
    }

    public static void Fan(Pen g, double cx, double cy, double r)
    {
        g.Circle(Ink.Main, cx, cy, r, true).Circle(Ink.Secondary, cx, cy, r - 3).Circle(Ink.Main, cx, cy, r * 0.22);
        var blades = new System.Text.StringBuilder();
        for (var i = 0; i < 9; i++)
        {
            double s = i * 40 * Math.PI / 180, e = s + 0.9;
            // A pá para no miolo e antes do aro: em qualquer ângulo continua dentro da ventoinha.
            blades.Append($"M{Pen.N(cx + (Math.Cos(s) * r * 0.26))},{Pen.N(cy + (Math.Sin(s) * r * 0.26))} ")
                .Append($"Q{Pen.N(cx + (Math.Cos(s + 0.2) * r * 0.75))},{Pen.N(cy + (Math.Sin(s + 0.2) * r * 0.75))} ")
                .Append($"{Pen.N(cx + (Math.Cos(e) * r * 0.88))},{Pen.N(cy + (Math.Sin(e) * r * 0.88))} ");
        }

        g.Fans.Add(new FanShape(cx, cy, r, blades.ToString()));
    }

    /// <summary>Soquete visto de cima: pinos com alavanca (AM4), moldura de pressão (AM5, LGA) ou genérico.</summary>
    public static void Socket(Pen g, double x, double y, double s, SocketStyle style, bool igpu)
    {
        var k = s / 92;
        double h = s;
        switch (style)
        {
            case SocketStyle.Frame:
                h = s * 0.92;
                g.Rect(Ink.Secondary, x - (14 * k), y - (10 * k), s + (28 * k), s + (20 * k), 3);
                g.Line(Ink.Secondary, (x + s + (14 * k), y - (4 * k)), (x + s + (24 * k), y - (4 * k)), (x + s + (24 * k), y + s + (4 * k)), (x + s + (14 * k), y + s + (4 * k)));
                g.Rect(Ink.Main, x, y, s, h, 3, true);
                g.Rect(Ink.Secondary, x + (s * 0.12), y + (s * 0.1), s * 0.76, s * 0.72, 5);
                break;
            default:
                g.Rect(Ink.Secondary, x - (12 * k), y - (12 * k), s + (24 * k), s + (24 * k), 3);
                if (style == SocketStyle.PinsLever)
                {
                    g.Line(Ink.Secondary, (x - (12 * k), y + (s * 0.3)), (x - (24 * k), y + (s * 0.3)), (x - (24 * k), y + (s * 0.7)), (x - (12 * k), y + (s * 0.7)));
                }

                g.Rect(Ink.Main, x, y, s, s, 3, true);
                g.Rect(Ink.Secondary, x + (s * 0.14), y + (s * 0.14), s * 0.72, s * 0.72, 6);
                break;
        }

        g.Polygon(Ink.Gold, false, (x + 4, y + h - 12), (x + 12, y + h - 4), (x + 4, y + h - 4));
        if (igpu)
        {
            g.Rect(Ink.Igpu, x + (s * 0.52), y + (s * 0.24), s * 0.26, s * 0.42, 2, true);
        }
    }

    /// <summary>Processador soldado (notebook, mini-PC): só o chip.</summary>
    public static void Chip(Pen g, double x, double y, double s, bool igpu)
    {
        g.Rect(Ink.Main, x, y, s, s, 3, true).Rect(Ink.Secondary, x + 8, y + 8, s - 16, s - 16, 2);
        if (igpu)
        {
            g.Rect(Ink.Igpu, x + (s * 0.55), y + (s * 0.25), s * 0.25, s * 0.45, 1.5, true);
        }
    }

    /// <summary>SoC (ARM): um chip só com processador, vídeo e NPU dentro.</summary>
    public static void Soc(Pen g, double x, double y, double s)
    {
        g.Rect(Ink.Main, x, y, s, s, 5, true);
        g.Rect(Ink.Secondary, x + (s * 0.1), y + (s * 0.1), s * 0.36, s * 0.8, 3);
        g.Rect(Ink.Igpu, x + (s * 0.54), y + (s * 0.1), s * 0.36, s * 0.48, 3, true);
        g.Rect(Ink.Secondary, x + (s * 0.54), y + (s * 0.66), s * 0.36, s * 0.24, 3);
    }

    public static void Dimms(Pen g, double x, double y, double step, double h, int slots, IReadOnlySet<int> filled)
    {
        var w = step * 12 / 22;
        for (var i = 0; i < slots; i++)
        {
            var sx = x + (i * step);
            g.Rect(Ink.Divider, sx, y, w, h, 2);
            if (filled.Contains(i))
            {
                g.Rect(Ink.Main, sx + (w * 0.12), y + 3, w * 0.76, h - 6, 1.5, true);
                for (var k = y + 14; k < y + h - 14; k += 15)
                {
                    g.Rect(Ink.Secondary, sx + (w * 0.26), k, w * 0.48, 10, 1);
                }
            }
        }
    }

    public static void SoDimms(Pen g, double x, double y, double w, int slots, IReadOnlySet<int> filled)
    {
        for (var i = 0; i < slots; i++)
        {
            var sy = y + (i * 24);
            g.Rect(Ink.Divider, x, sy, w, 14, 2);
            if (filled.Contains(i))
            {
                g.Rect(Ink.Main, x + 3, sy + 2, w - 6, 10, 1.5, true);
                for (var k = x + 12; k < x + w - 14; k += 16)
                {
                    g.Rect(Ink.Secondary, k, sy + 4, 10, 6, 1);
                }
            }
        }
    }

    /// <summary>Memória soldada: um bloco de chips, nunca pentes de mentira.</summary>
    public static void SolderedRam(Pen g, double x, double y)
    {
        for (var i = 0; i < 4; i++)
        {
            g.Rect(Ink.Main, x + (i * 34), y, 26, 18, 1.5, true).Line(Ink.Divider, (x + 4 + (i * 34), y + 9), (x + 22 + (i * 34), y + 9));
        }
    }

    public static void Nvme(Pen g, double x, double y, double l, double h)
    {
        g.Rect(Ink.Main, x, y, l, h, 2, true);
        g.Rect(Ink.Secondary, x + (l * 0.14), y + 4, l * 0.16, h - 8, 1.5);
        g.Rect(Ink.Secondary, x + (l * 0.36), y + 4, l * 0.22, h - 8, 1.5);
        g.Rect(Ink.Secondary, x + (l * 0.62), y + 4, l * 0.22, h - 8, 1.5);
        g.Circle(Ink.Secondary, x + l + 8, y + (h / 2), 3.5);
        for (var i = x + 2; i < x + (l * 0.09); i += 3)
        {
            g.Line(Ink.Gold, (i, y + 3), (i, y + h - 3));
        }
    }

    /// <summary>HD de 3,5": o prato e o braço de leitura por cima da tampa.</summary>
    public static void Hdd(Pen g, double x, double y, double w, double h)
    {
        g.Rect(Ink.Main, x, y, w, h, 5, true);
        g.Circle(Ink.Secondary, x + (w * 0.5), y + (h * 0.4), w * 0.38).Circle(Ink.Secondary, x + (w * 0.5), y + (h * 0.4), w * 0.09);
        g.Line(Ink.Secondary, (x + (w * 0.82), y + (h * 0.82)), (x + (w * 0.62), y + (h * 0.5)));
        g.Circle(Ink.Secondary, x + (w * 0.82), y + (h * 0.82), w * 0.067);
        g.Rect(Ink.Secondary, x + (w * 0.1), y + (h * 0.87), w * 0.45, h * 0.08, 2);
        foreach (var (a, b) in new[] { (0.077, 0.053), (0.923, 0.053), (0.077, 0.947), (0.923, 0.947) })
        {
            g.Circle(Ink.Divider, x + (w * a), y + (h * b), 2.5);
        }
    }

    /// <summary>SSD de 2,5": caixa fina, etiqueta e o conector na ponta.</summary>
    public static void SataSsd(Pen g, double x, double y, double w, double h)
    {
        g.Rect(Ink.Main, x, y, w, h, 4, true);
        g.Rect(Ink.Secondary, x + (w * 0.13), y + (h * 0.13), w * 0.74, h * 0.5, 3);
        g.Line(Ink.Secondary, (x + (w * 0.24), y + (h * 0.28)), (x + (w * 0.76), y + (h * 0.28)));
        g.Line(Ink.Secondary, (x + (w * 0.24), y + (h * 0.37)), (x + (w * 0.58), y + (h * 0.37)));
        g.Rect(Ink.Gold, x + (w * 0.22), y + h - 6, w * 0.56, 4);
    }
}
