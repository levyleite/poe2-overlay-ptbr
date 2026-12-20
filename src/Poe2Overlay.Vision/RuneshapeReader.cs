using System.Text.RegularExpressions;
using Poe2Overlay.Core.Capture;
using Poe2Overlay.Domain.Text;
using Poe2Overlay.Pricing;
using Windows.Globalization;
using Windows.Media.Ocr;

namespace Poe2Overlay.Vision;

/// <summary>One reward line of the Expedition "Runeshape Combinations" panel, priced.</summary>
/// <param name="Top">Line top/bottom in the captured image (px), to draw the price next to it.</param>
public sealed record RuneshapeLine(int Top, int Bottom, string RawText, int Quantity, string? Name, double Similarity,
                                   double? UnitDivine, double? TotalDivine)
{
    public bool IsBest { get; set; }
}

/// <summary>
/// Reads the reward lines ("1x Thane Girt's Rune of Wildness") from ONE captured image of the panel,
/// and matches each name to a priced item, tolerating OCR typos ("Cirt" for "Girt", "IX" for "1x").
/// </summary>
public sealed partial class RuneshapeReader
{
    public const double MinSimilarity = 0.82;
    private readonly OcrEngine _engine;

    public RuneshapeReader()
    {
        _engine = OcrEngine.TryCreateFromLanguage(new Language("en-US"))
                  ?? OcrEngine.TryCreateFromLanguage(new Language("pt-BR"))
                  ?? OcrEngine.TryCreateFromUserProfileLanguages()
                  ?? throw new InvalidOperationException("Nenhum idioma de OCR do Windows instalado.");
    }

    // quantity may come back as "1x", "IX", "lx", "l x", "|x", "2 x" ...
    [GeneratedRegex(@"(?<q>[0-9Il|]{1,3})\s?[xX×]\s+(?<name>[A-Za-z].*)$")]
    private static partial Regex LineRegex();

    public async Task<IReadOnlyList<RuneshapeLine>> ReadAsync(PixelImage panel, PriceBook book)
    {
        // 2× helps the small serif font; the OCR reads the whole panel in one pass.
        var image = StackCountReader.Upscale(panel, 2);
        using var bitmap = ImageCodec.ToSoftwareBitmap(image);
        var ocr = await _engine.RecognizeAsync(bitmap);

        var names = book.StackableNames.ToList();
        var lines = new List<RuneshapeLine>();
        foreach (var line in ocr.Lines)
        {
            var text = line.Text.Trim();
            var m = LineRegex().Match(text);
            var qty = 1;
            string rawName;
            if (m.Success)
            {
                var qtyText = m.Groups["q"].Value.Replace('I', '1').Replace('l', '1').Replace('|', '1');
                if (!int.TryParse(qtyText, out qty) || qty <= 0) qty = 1;
                rawName = m.Groups["name"].Value.Trim();
            }
            else
            {
                // no "1x" (cut off or misread): accept the line only if it is clearly a known item name
                rawName = text;
            }

            var (best, sim) = BestMatch(rawName, names);
            if (!m.Success && sim < 0.9) continue;
            double? unit = null;
            if (best is not null && sim >= MinSimilarity && book.TryGetStackable(best, out var price)) unit = price.DivineValue;

            var top = (int)Math.Floor(line.Words.Min(w => w.BoundingRect.Y) / 2);
            var bottom = (int)Math.Ceiling(line.Words.Max(w => w.BoundingRect.Y + w.BoundingRect.Height) / 2);
            lines.Add(new RuneshapeLine(top, bottom, text, qty, sim >= MinSimilarity ? best : null, sim, unit, unit * qty));
        }

        var top1 = lines.Where(l => l.TotalDivine is not null).MaxBy(l => l.TotalDivine);
        if (top1 is not null) top1.IsBest = true;
        return lines;
    }

    /// <summary>Closest name by normalized edit distance (1 = identical).</summary>
    internal static (string? Name, double Similarity) BestMatch(string raw, IReadOnlyList<string> names)
    {
        var a = TextNormalizer.Normalize(raw);
        string? best = null;
        double bestSim = 0;
        foreach (var n in names)
        {
            var b = TextNormalizer.Normalize(n);
            if (Math.Abs(a.Length - b.Length) > Math.Max(a.Length, b.Length) * (1 - MinSimilarity) + 1) continue;
            var sim = 1.0 - (double)Levenshtein(a, b) / Math.Max(a.Length, b.Length);
            if (sim > bestSim) { bestSim = sim; best = n; }
        }
        return (best, bestSim);
    }

    private static int Levenshtein(string a, string b)
    {
        var prev = new int[b.Length + 1];
        var cur = new int[b.Length + 1];
        for (var j = 0; j <= b.Length; j++) prev[j] = j;
        for (var i = 1; i <= a.Length; i++)
        {
            cur[0] = i;
            for (var j = 1; j <= b.Length; j++)
                cur[j] = Math.Min(Math.Min(cur[j - 1] + 1, prev[j] + 1), prev[j - 1] + (a[i - 1] == b[j - 1] ? 0 : 1));
            (prev, cur) = (cur, prev);
        }
        return prev[b.Length];
    }
}
