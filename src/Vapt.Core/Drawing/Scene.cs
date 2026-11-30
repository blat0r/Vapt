using System.Globalization;
using System.Text;

namespace Vapt.Core.Drawing;

public readonly record struct PointD(double X, double Y);

public readonly record struct SizeD(double W, double H);

public readonly record struct RectD(double X, double Y, double W, double H)
{
    public double Right => X + W;

    public double Bottom => Y + H;

    public bool Intersects(RectD o) => X < o.Right && o.X < Right && Y < o.Bottom && o.Y < Bottom;

    public bool Contains(double x, double y) => x >= X - 0.01 && x <= Right + 0.01 && y >= Y - 0.01 && y <= Bottom + 0.01;

    public RectD Union(RectD o) => Of(Math.Min(X, o.X), Math.Min(Y, o.Y), Math.Max(Right, o.Right), Math.Max(Bottom, o.Bottom));

    public static RectD Of(double left, double top, double right, double bottom) => new(left, top, right - left, bottom - top);
}

/// <summary>O papel do traço: cada um vira um pincel do tema.</summary>
public enum Ink
{
    Main,
    Secondary,
    Divider,
    Gold,
    Assembly,
    Igpu,
}

/// <summary>Traços do mesmo papel juntos num caminho só (poucos elementos na tela).</summary>
public sealed record Shape(Ink Ink, string PathData, bool Filled);

/// <summary>As pás ficam à parte porque giram em volta do centro.</summary>
public sealed record FanShape(double X, double Y, double R, string BladesData);

public enum MotionRole
{
    OnBoard,
    Gpu,
}

public enum LabelSide
{
    Left,
    Right,
    Top,
}

public sealed record ScenePart(
    string Id,
    RectD Box,
    PointD Anchor,
    LabelSide Side,
    MotionRole Role,
    int DelayMs,
    double SlideFromY,
    IReadOnlyList<Shape> Shapes,
    IReadOnlyList<FanShape> Fans);

public sealed record Scene(RectD Bounds, IReadOnlyList<Shape> Board, IReadOnlyList<Shape> Cables, IReadOnlyList<ScenePart> Parts, IReadOnlyList<string> Overflow);

/// <summary>
/// Caneta que acumula traços em caminhos do XAML, sempre com ponto decimal. Junta só os vizinhos
/// do mesmo papel: um preenchimento por cima continua escondendo o que está embaixo.
/// </summary>
public sealed class Pen
{
    private readonly List<(Ink Ink, bool Filled, StringBuilder Path)> _runs = [];
    private double _left = double.MaxValue, _top = double.MaxValue, _right = double.MinValue, _bottom = double.MinValue;

    public RectD Bounds => _runs.Count == 0 ? default : RectD.Of(_left, _top, _right, _bottom);

    public List<FanShape> Fans { get; } = [];

    // "F1": figuras sobrepostas não viram buraco.
    public IReadOnlyList<Shape> Shapes => _runs.Select(r => new Shape(r.Ink, "F1 " + r.Path, r.Filled)).ToList();

    /// <summary>Caminho já pronto (as pás de uma ventoinha que não gira).</summary>
    public Pen Raw(Ink ink, string data)
    {
        Run(ink, false).Append(data);
        return this;
    }

    public Pen Rect(Ink ink, double x, double y, double w, double h, double r = 0, bool fill = false)
    {
        r = Math.Min(r, Math.Min(w, h) / 2);
        var p = Run(ink, fill);
        if (r <= 0)
        {
            p.Append($"M{N(x)},{N(y)} L{N(x + w)},{N(y)} L{N(x + w)},{N(y + h)} L{N(x)},{N(y + h)} Z ");
        }
        else
        {
            string a = $"A{N(r)},{N(r)} 0 0 1 ";
            p.Append($"M{N(x + r)},{N(y)} L{N(x + w - r)},{N(y)} {a}{N(x + w)},{N(y + r)} L{N(x + w)},{N(y + h - r)} {a}{N(x + w - r)},{N(y + h)} L{N(x + r)},{N(y + h)} {a}{N(x)},{N(y + h - r)} L{N(x)},{N(y + r)} {a}{N(x + r)},{N(y)} Z ");
        }

        Grow(x, y);
        Grow(x + w, y + h);
        return this;
    }

    public Pen Circle(Ink ink, double cx, double cy, double r, bool fill = false)
    {
        Run(ink, fill).Append($"M{N(cx - r)},{N(cy)} A{N(r)},{N(r)} 0 1 1 {N(cx + r)},{N(cy)} A{N(r)},{N(r)} 0 1 1 {N(cx - r)},{N(cy)} Z ");
        Grow(cx - r, cy - r);
        Grow(cx + r, cy + r);
        return this;
    }

    public Pen Line(Ink ink, params (double X, double Y)[] points) => Lines(ink, false, false, points);

    public Pen Polygon(Ink ink, bool fill, params (double X, double Y)[] points) => Lines(ink, fill, true, points);

    public Pen Curve(Ink ink, double x1, double y1, double cx1, double cy1, double cx2, double cy2, double x2, double y2)
    {
        Run(ink, false).Append($"M{N(x1)},{N(y1)} C{N(cx1)},{N(cy1)} {N(cx2)},{N(cy2)} {N(x2)},{N(y2)} ");
        foreach (var (x, y) in new[] { (x1, y1), (cx1, cy1), (cx2, cy2), (x2, y2) })
        {
            Grow(x, y);
        }

        return this;
    }

    private Pen Lines(Ink ink, bool fill, bool close, (double X, double Y)[] points)
    {
        var p = Run(ink, fill);
        for (var i = 0; i < points.Length; i++)
        {
            p.Append(i == 0 ? 'M' : 'L').Append(N(points[i].X)).Append(',').Append(N(points[i].Y)).Append(' ');
            Grow(points[i].X, points[i].Y);
        }

        if (close)
        {
            p.Append("Z ");
        }

        return this;
    }

    private StringBuilder Run(Ink ink, bool filled)
    {
        if (_runs.Count == 0 || _runs[^1].Ink != ink || _runs[^1].Filled != filled)
        {
            _runs.Add((ink, filled, new StringBuilder()));
        }

        return _runs[^1].Path;
    }

    private void Grow(double x, double y)
    {
        _left = Math.Min(_left, x);
        _top = Math.Min(_top, y);
        _right = Math.Max(_right, x);
        _bottom = Math.Max(_bottom, y);
    }

    public static string N(double v) => Math.Round(v, 2).ToString(CultureInfo.InvariantCulture);
}
