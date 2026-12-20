using Poe2Overlay.Core.Capture;

namespace Poe2Overlay.Vision;

/// <summary>
/// Greater / Perfect currency shares the normal orb's icon; the game only paints "II" / "III" in the cell's
/// bottom-right corner. This counts those white vertical strokes in a cell crop: 0 = none, 2 = II, 3 = III,
/// -1 = something else is written there (e.g. "XIX" on other items).
/// </summary>
public static class TierNumeralReader
{
    public static int CountBars(PixelImage cell)
    {
        var x0 = (int)(cell.Width * 0.50);
        var y0 = (int)(cell.Height * 0.55);
        int w = cell.Width - x0, h = cell.Height - y0;
        if (w < 4 || h < 4) return 0;

        // white/silver text: bright and unsaturated (the gold/blue orb art is saturated)
        var mask = new bool[w * h];
        var px = cell.Bgra;
        for (var y = 0; y < h; y++)
            for (var x = 0; x < w; x++)
            {
                var i = ((y0 + y) * cell.Width + x0 + x) * 4;
                int b = px[i], g = px[i + 1], r = px[i + 2];
                var max = Math.Max(r, Math.Max(g, b));
                var min = Math.Min(r, Math.Min(g, b));
                mask[y * w + x] = min > 165 && max - min < 45;
            }

        var minBarHeight = Math.Max(4, cell.Height * 0.12);
        var maxBarWidth = Math.Max(3, cell.Width * 0.09);
        var bars = new List<(int Left, int Right, int Top, int Bottom)>();
        var wide = 0;
        var seen = new bool[mask.Length];
        var stack = new Stack<int>();
        for (var start = 0; start < mask.Length; start++)
        {
            if (!mask[start] || seen[start]) continue;
            int left = int.MaxValue, right = -1, top = int.MaxValue, bottom = -1, count = 0;
            stack.Push(start);
            seen[start] = true;
            while (stack.Count > 0)
            {
                var p = stack.Pop();
                int x = p % w, y = p / w;
                count++;
                left = Math.Min(left, x); right = Math.Max(right, x);
                top = Math.Min(top, y); bottom = Math.Max(bottom, y);
                foreach (var q in new[] { p - 1, p + 1, p - w, p + w })
                {
                    if (q < 0 || q >= mask.Length || seen[q] || !mask[q]) continue;
                    if ((q == p - 1 || q == p + 1) && q / w != y) continue;
                    seen[q] = true;
                    stack.Push(q);
                }
            }
            int bw = right - left + 1, bh = bottom - top + 1;
            if (bh < minBarHeight) continue; // specks, highlights
            if (bw <= maxBarWidth && bh >= 2 * bw) bars.Add((left, right, top, bottom));
            else if (count > bh) wide++; // a letter like X or V
        }

        if (bars.Count == 0) return wide > 0 ? -1 : 0;
        // the strokes of one numeral share their baseline and height
        var medianBottom = bars.Select(b => b.Bottom).OrderBy(v => v).ElementAt(bars.Count / 2);
        var aligned = bars.Where(b => Math.Abs(b.Bottom - medianBottom) <= 2).OrderBy(b => b.Left).ToList();
        if (wide > 0) return -1;
        return aligned.Count;
    }
}
