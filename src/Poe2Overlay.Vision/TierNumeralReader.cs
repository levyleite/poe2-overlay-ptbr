using Poe2Overlay.Core.Capture;

namespace Poe2Overlay.Vision;

/// <summary>
/// Items that share one icon get a white Roman numeral painted in the cell's bottom-right corner:
/// Greater / Perfect currency ("II" / "III") and uncut gems (their level, "XX" = 20).
/// Reads it: 0 = nothing written, -1 = something unreadable.
/// </summary>
public static class TierNumeralReader
{
    public static int Read(PixelImage cell)
    {
        int W = cell.Width, H = cell.Height;
        var x0 = (int)(W * 0.20);
        var y0 = (int)(H * 0.55);
        int w = W - x0, h = H - y0;
        if (w < 4 || h < 4) return 0;

        // white/silver text: bright and unsaturated (gold/blue/red icon art is saturated)
        var mask = new bool[w * h];
        var px = cell.Bgra;
        for (var y = 0; y < h; y++)
            for (var x = 0; x < w; x++)
            {
                var i = ((y0 + y) * W + x0 + x) * 4;
                int b = px[i], g = px[i + 1], r = px[i + 2];
                var max = Math.Max(r, Math.Max(g, b));
                var min = Math.Min(r, Math.Min(g, b));
                mask[y * w + x] = min > 165 && max - min < 45;
            }
        bool On(int x, int y) => mask[y * w + x];

        // text band = the rows of the rightmost letter (every numeral ends with a full-height I, V or X at the
        // right edge); icon highlights elsewhere in the corner then do not stretch the band
        var anyInCol = new bool[w];
        for (var x = 0; x < w; x++)
            for (var y = 0; y < h && !anyInCol[x]; y++) anyInCol[x] = On(x, y);
        // runs of lit columns from the right; skip specks until the first letter-sized run
        int top = h, bottom = -1;
        for (var re = w - 1; re >= 0 && re >= w - W * 0.35;)
        {
            if (!anyInCol[re]) { re--; continue; }
            var rs = re;
            while (rs > 0 && anyInCol[rs - 1]) rs--;
            // contiguous lit rows going up from the lowest one (a speck above the letter is not part of it)
            var rowLit = new bool[h];
            for (var y = 0; y < h; y++)
                for (var x = rs; x <= re && !rowLit[y]; x++) rowLit[y] = On(x, y);
            var b = Array.LastIndexOf(rowLit, true);
            var t = b;
            while (t > 0 && rowLit[t - 1]) t--;
            var runH = b < 0 ? 0 : b - t + 1;
            if (runH >= Math.Max(4, H * 0.12) && runH <= H * 0.35) { top = t; bottom = b; break; }
            re = rs - 1;
        }
        var bandH = bottom - top + 1;
        if (bottom < 0) return 0; // no numeral

        // letters = runs of non-empty columns; letters that touch (serifs) are split by their expected width
        var colCount = new int[w];
        for (var x = 0; x < w; x++)
            for (var y = top; y <= bottom; y++) if (On(x, y)) colCount[x]++;
        var letterWidth = 0.9 * bandH; // X and V are about as wide as tall; I is thin
        var segments = new List<(int Start, int End)>();
        for (var x = 0; x < w;)
        {
            if (colCount[x] == 0) { x++; continue; }
            var s = x;
            while (x < w && colCount[x] > 0) x++;
            var e = x - 1;
            var width = e - s + 1;
            var parts = width > 1.5 * letterWidth ? Math.Max(1, (int)Math.Round(width / letterWidth)) : 1;
            for (var p = 0; p < parts; p++)
                segments.Add((s + width * p / parts, s + width * (p + 1) / parts - 1));
        }

        // keep full-height letters chained from the right edge
        var letters = new List<char>();
        var lastStart = -1;
        for (var k = segments.Count - 1; k >= 0; k--)
        {
            var (s, e) = segments[k];
            int rowsLit = 0;
            for (var y = top; y <= bottom; y++)
            {
                var any = false;
                for (var x = s; x <= e && !any; x++) any = On(x, y);
                if (any) rowsLit++;
            }
            if (rowsLit < 0.7 * bandH) { if (letters.Count > 0) break; continue; }
            if (letters.Count == 0 && e < w - W * 0.25) return 0; // numerals sit at the right edge
            if (lastStart >= 0 && lastStart - e > W * 0.16) break;
            letters.Add(Classify(s, e, top, bottom, On, W));
            lastStart = s;
        }
        if (letters.Count == 0) return 0;
        letters.Reverse();
        return Roman(new string(letters.ToArray()));
    }

    /// <summary>I: a thin bar. V: wide at the top, narrow at the bottom. X: wide at both ends.</summary>
    private static char Classify(int s, int e, int top, int bottom, Func<int, int, bool> on, int cellWidth)
    {
        int gw = e - s + 1, gh = bottom - top + 1;
        if (gw <= Math.Max(3, cellWidth * 0.09) && gh >= 2 * gw) return 'I';
        var band = Math.Max(1, gh / 4);
        int Span(int y0, int y1)
        {
            int lo = int.MaxValue, hi = -1;
            for (var y = y0; y <= y1; y++)
                for (var x = s; x <= e; x++)
                    if (on(x, y)) { lo = Math.Min(lo, x); hi = Math.Max(hi, x); }
            return hi < 0 ? 0 : hi - lo + 1;
        }
        return Span(bottom - band + 1, bottom) < 0.6 * Span(top, top + band - 1) ? 'V' : 'X';
    }

    internal static int Roman(string s)
    {
        if (s.Length == 0) return 0;
        static int Val(char c) => c switch { 'I' => 1, 'V' => 5, 'X' => 10, _ => 0 };
        var total = 0;
        for (var i = 0; i < s.Length; i++)
        {
            var v = Val(s[i]);
            if (i + 1 < s.Length && Val(s[i + 1]) > v) total -= v; else total += v;
        }
        // reject impossible strings ("VV", "IIII"...) rather than guess
        return ToRoman(total) == s ? total : -1;
    }

    private static string ToRoman(int n)
    {
        if (n is <= 0 or > 39) return "";
        var s = new string('X', n / 10);
        n %= 10;
        return s + n switch
        {
            9 => "IX", >= 5 => "V" + new string('I', n - 5), 4 => "IV", _ => new string('I', n),
        };
    }
}
