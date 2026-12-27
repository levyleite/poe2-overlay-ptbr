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

    /// <summary>A finished gem ("Skill: Rain of Blades"): not in the price book, its price comes from the trade site.</summary>
    public bool IsGem { get; init; }

    /// <summary>The panel does not say how many come ("Verisium Pile"): only the unit price is known.</summary>
    public bool UnknownQuantity { get; init; }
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

    [GeneratedRegex(@"\b(?:Skill|Support|Spirit|Meta)\s?[:;.]\s*(?<name>[A-Za-z].*)$")]
    private static partial Regex GemRegex();

    [GeneratedRegex(@"(?<name>[A-Z][a-z]+) Pile$")]
    private static partial Regex PileRegex();

    /// <param name="gemNames">English gem names, to recognize the "Skill:" and "Support:" rewards.</param>
    public async Task<IReadOnlyList<RuneshapeLine>> ReadAsync(PixelImage panel, PriceBook book, IReadOnlyList<string>? gemNames = null)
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
            var top = (int)Math.Floor(line.Words.Min(w => w.BoundingRect.Y) / 2);
            var bottom = (int)Math.Ceiling(line.Words.Max(w => w.BoundingRect.Y + w.BoundingRect.Height) / 2);
            if (Special(text, top, bottom, book, gemNames ?? []) is { } special) { lines.Add(special); continue; }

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

            lines.Add(new RuneshapeLine(top, bottom, text, qty, sim >= MinSimilarity ? best : null, sim, unit, unit * qty));
        }

        MarkBest(lines);
        return lines;
    }

    /// <summary>Stars the most valuable line; call again when a price arrives later.</summary>
    public static void MarkBest(IReadOnlyList<RuneshapeLine> lines)
    {
        var best = lines.Where(l => l.TotalDivine is not null).MaxBy(l => l.TotalDivine);
        foreach (var l in lines) l.IsBest = ReferenceEquals(l, best);
    }

    /// <summary>Rewards written without "1x": gems and piles. Null for any other line.</summary>
    internal static RuneshapeLine? Special(string text, int top, int bottom, PriceBook book, IReadOnlyList<string> gemNames)
    {
        if (GemRegex().Match(text) is { Success: true } gem)
        {
            var (name, sim) = BestMatch(gem.Groups["name"].Value, gemNames);
            if (name is null || sim < MinSimilarity) return new RuneshapeLine(top, bottom, text, 1, null, sim, null, null);
            double? listed = book.TryGetStackable(name, out var p) ? p.DivineValue : null; // lineage supports are on poe.ninja
            return new RuneshapeLine(top, bottom, text, 1, name, sim, listed, listed) { IsGem = listed is null };
        }
        if (PileRegex().Match(text) is { Success: true } pile && book.TryGetStackable(pile.Groups["name"].Value, out var unit))
            return new RuneshapeLine(top, bottom, text, 1, unit.Name, 1, unit.DivineValue, null) { UnknownQuantity = true };
        return null;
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
