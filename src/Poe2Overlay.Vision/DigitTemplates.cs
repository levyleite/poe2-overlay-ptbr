namespace Poe2Overlay.Vision;

/// <summary>
/// The stack-number glyphs of the game font, as 8×12 coverage maps (one hex digit per cell, 0 = empty, f = full),
/// captured from real 1080p screenshots. A glyph is read when it is clearly closest to one digit; otherwise the
/// caller falls back to OCR (other resolutions render slightly different glyphs).
/// </summary>
internal static class DigitTemplates
{
    public const int W = 8, H = 12;
    public const double MaxDistance = 0.16, MinLead = 0.08;

    // 1080p glyphs, captured with poe2ov digits <print> .... The thin joints of the 9 are not white
    // enough, so it always comes as two pieces, left (L) and right (R)
    private static readonly (char Digit, double Aspect, double[] Map)[] Known = Parse(new (char, string)[]
    {
        ('0', "32:00b88fb0086227eb493003cff400004ff400004ff400004ff400004ff400004fff40004fff400394be7446800bfffb00"),
        ('1', "15:ffffffff447fffff004fffff004fffff004fffff004fffff004fffff004fffff004fffff004fffff004fffff004fffff"),
        ('2', "24:00004fff00004fff00003bdf0000008f00004fff00004f9400036b60000bb00008f40000b8410000f9444444ffffffff"),
        ('3', "1a:0000ff000000ffbb0000ffff0088ff8800ffff0000ffff000000ffff000044ff000000ff000088884444bb00ffff0000"),
        ('4', "26:0000ffb00000ffb000288db006880bb00bb00bb00bb00bb0f4000bb0fcbbbeeb8888ffd800008db000000bb000000bb0"),
        ('5', "20:fffffffff9444444f8000000fb886000bbbb942000004f8000004fff0000149f000028bf00004fb800036b60000bb000"),
        ('6', "29:0008fb0000b80000086200000b400000be400000ff404860ff4049d8ff4004ffff4004ffbe4004eb0b4004b000bffb00"),
        ('7', "20:ffffffff4444449f0000288800004f8000036b60000bb000000bb000000bb0000488600008f4000048b30000f8000000"),
        ('8', "23:004ff4000bb00bffbeb0037fffb000144ceb0000069f88600688ffd84980befff40008cff400004ff400004f0bffffb0"),
        ('L', "20:004ff400004ff400004ff400004ff400ffb00000ffb00000ffb00000ffb00000fffff400fffff400004fffff004fffff"),
        ('R', "1a:00ff00000044bb000000ff000000ff880000ffff0000ffff0000ff000000ff000000ff000088ff0044ffbb00ffff0000"),
    });

    public static string Signature(List<int> pixels, int imageWidth, int x0, int x1, int y0, int y1)
    {
        int bw = x1 - x0 + 1, bh = y1 - y0 + 1;
        var on = new HashSet<int>(pixels);
        const int sub = 4; // 4×4 samples per target cell: works for glyphs smaller or larger than 8×12
        var chars = new char[W * H];
        for (var ty = 0; ty < H; ty++)
        for (var tx = 0; tx < W; tx++)
        {
            var hits = 0;
            for (var sy = 0; sy < sub; sy++)
            for (var sx = 0; sx < sub; sx++)
            {
                var x = (int)((tx + (sx + 0.5) / sub) * bw / W);
                var y = (int)((ty + (sy + 0.5) / sub) * bh / H);
                if (on.Contains((y0 + y) * imageWidth + x0 + x)) hits++;
            }
            chars[ty * W + tx] = "0123456789abcdef"[(int)Math.Round(15.0 * hits / (sub * sub))];
        }
        var aspect = Math.Clamp((int)Math.Round(64.0 * bw / bh), 0, 255);
        return aspect.ToString("x2") + ":" + new string(chars);
    }

    public static bool TryRead(IReadOnlyList<string> signatures, out int value)
    {
        value = 0;
        if (Known.Length == 0 || signatures.Count == 0) return false;
        var digits = new char[signatures.Count];
        for (var i = 0; i < signatures.Count; i++)
        {
            var (aspect, map) = Decode(signatures[i]);
            var best = Known.Where(k => Math.Abs(Math.Log(aspect / k.Aspect)) < 0.25) // a "1" is thin, a "0" is not
                            .Select(k => (k.Digit, D: Distance(map, k.Map)))
                            .GroupBy(x => x.Digit).Select(g => (Digit: g.Key, D: g.Min(x => x.D)))
                            .OrderBy(x => x.D).ToList();
            if (best.Count == 0 || best[0].D > MaxDistance) return false;
            if (best.Count > 1 && best[1].D - best[0].D < MinLead) return false;
            digits[i] = best[0].Digit;
        }
        return int.TryParse(new string(digits).Replace("LR", "9"), out value) && value > 0;
    }

    private static double Distance(double[] a, double[] b)
    {
        double sum = 0;
        for (var i = 0; i < a.Length; i++) sum += Math.Abs(a[i] - b[i]);
        return sum / a.Length;
    }

    private static (double Aspect, double[] Map) Decode(string s)
    {
        var aspect = Math.Max(1, Convert.ToInt32(s[..2], 16)) / 64.0;
        return (aspect, s[3..].Select(c => Convert.ToInt32(c.ToString(), 16) / 15.0).ToArray());
    }

    private static (char, double, double[])[] Parse((char Digit, string Sig)[] items) =>
        items.Select(i => { var (a, m) = Decode(i.Sig); return (i.Digit, a, m); }).ToArray();
}
