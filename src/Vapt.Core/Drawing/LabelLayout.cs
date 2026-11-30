namespace Vapt.Core.Drawing;

public sealed record LabelRequest(string PartId, PointD Anchor, LabelSide Side, SizeD Size);

public sealed record LabelBox(string PartId, RectD Rect, PointD LeaderEnd);

/// <summary>
/// Onde fica cada rótulo: encostado no lado dele, na altura da peça, sem cobrir outro rótulo e sem
/// sair da área. Devolve nulo se não couber (a página troca para rótulos menores ou para a lista).
/// </summary>
public static class LabelLayout
{
    public const double Gap = 6, Margin = 8;

    public static IReadOnlyList<LabelBox>? Place(IReadOnlyList<LabelRequest> requests, SizeD view, RectD drawing, double reach = 26)
    {
        var boxes = new Dictionary<string, RectD>();
        var tops = requests.Where(r => r.Side == LabelSide.Top).ToList();
        var topOf = Margin;
        if (tops.Count > 0)
        {
            var total = tops.Sum(r => r.Size.W) + (Gap * (tops.Count - 1));
            if (total > view.W - (2 * Margin))
            {
                return null;
            }

            var y = Math.Max(Margin, drawing.Y - 14 - tops.Max(r => r.Size.H));
            var x = Margin;
            var row = tops.OrderBy(r => r.Anchor.X).ToList();
            var xs = new double[row.Count];
            for (var k = 0; k < row.Count; k++)
            {
                xs[k] = Math.Max(x, row[k].Anchor.X - (row[k].Size.W / 2));
                x = xs[k] + row[k].Size.W + Gap;
            }

            var end = view.W - Margin;
            for (var k = row.Count - 1; k >= 0; k--)
            {
                xs[k] = Math.Min(xs[k], end - row[k].Size.W);
                end = xs[k] - Gap;
                boxes[row[k].PartId] = new RectD(xs[k], y, row[k].Size.W, row[k].Size.H);
            }
        }

        foreach (var side in new[] { LabelSide.Left, LabelSide.Right })
        {
            var list = requests.Where(r => r.Side == side).OrderBy(r => r.Anchor.Y).ToList();
            if (list.Count == 0)
            {
                continue;
            }

            var width = list.Max(r => r.Size.W);
            if (width > view.W - (2 * Margin))
            {
                return null;
            }

            // Começa abaixo do rótulo de cima só se os dois disputarem a mesma faixa.
            double X(LabelRequest r) => side == LabelSide.Left
                ? Math.Clamp(drawing.X - reach - r.Size.W, Margin, Math.Max(Margin, view.W - Margin - r.Size.W))
                : Math.Clamp(drawing.Right + reach, Margin, Math.Max(Margin, view.W - Margin - r.Size.W));
            var start = topOf;
            foreach (var t in boxes.Values)
            {
                if (list.Any(r => X(r) < t.Right + Gap && t.X < X(r) + r.Size.W + Gap))
                {
                    start = Math.Max(start, t.Bottom + Gap);
                }
            }

            var need = list.Sum(r => r.Size.H) + (Gap * (list.Count - 1));
            if (need > view.H - start - Margin)
            {
                return null;
            }

            // Desce empurrando; depois sobe o que passou do fim.
            var ys = new double[list.Count];
            var y = start;
            for (var k = 0; k < list.Count; k++)
            {
                ys[k] = Math.Max(y, list[k].Anchor.Y - (list[k].Size.H / 2));
                y = ys[k] + list[k].Size.H + Gap;
            }

            var limit = view.H - Margin;
            for (var k = list.Count - 1; k >= 0; k--)
            {
                ys[k] = Math.Min(ys[k], limit - list[k].Size.H);
                limit = ys[k] - Gap;
                boxes[list[k].PartId] = new RectD(X(list[k]), ys[k], list[k].Size.W, list[k].Size.H);
            }
        }

        var all = boxes.ToList();
        for (var a = 0; a < all.Count; a++)
        {
            for (var b = a + 1; b < all.Count; b++)
            {
                if (all[a].Value.Intersects(all[b].Value))
                {
                    return null;
                }
            }
        }

        return requests.Select(r =>
        {
            var box = boxes[r.PartId];
            var end = r.Side switch
            {
                LabelSide.Left => new PointD(box.Right, box.Y + (box.H / 2)),
                LabelSide.Right => new PointD(box.X, box.Y + (box.H / 2)),
                _ => new PointD(Math.Clamp(r.Anchor.X, box.X + 8, box.Right - 8), box.Bottom),
            };
            return new LabelBox(r.PartId, box, end);
        }).ToList();
    }
}
