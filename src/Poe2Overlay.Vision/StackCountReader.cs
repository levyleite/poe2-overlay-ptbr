using System.Text.RegularExpressions;
using Poe2Overlay.Core.Capture;
using Windows.Globalization;
using Windows.Media.Ocr;

namespace Poe2Overlay.Vision;

/// <summary>
/// Reads the stack-size numbers in the top-left corner of the matched cells: each corner is cropped from the
/// image that was ALREADY captured for this key press, binarized, enlarged and OCR'd. It never reads the screen.
/// </summary>
public sealed partial class StackCountReader
{
    private const int Scale = 5;
    private readonly OcrEngine _engine;

    public StackCountReader()
    {
        _engine = OcrEngine.TryCreateFromLanguage(new Language("en-US"))
                  ?? OcrEngine.TryCreateFromLanguage(new Language("pt-BR"))
                  ?? OcrEngine.TryCreateFromUserProfileLanguages()
                  ?? throw new InvalidOperationException("Nenhum idioma de OCR do Windows instalado.");
    }

    [GeneratedRegex(@"\d+")]
    private static partial Regex Digits();

    /// <summary>Fraction of the cell (from the top-left) cropped for the number; "207" needs about 60% of the width.</summary>
    internal const double CropWidth = 0.66, CropHeight = 0.38;

    /// <summary>When set, every image sent to OCR is saved here (tuning only).</summary>
    public string? DebugDirectory { get; set; }

    public async Task ReadAsync(PixelImage gridImage, GridSpec grid, IReadOnlyList<CellMatch> cells)
    {
        foreach (var c in cells.Where(c => c.Item is not null))
        {
            var cell = grid.CellInImage(c.Column, c.Row);
            var crop = gridImage.Crop(new PixelRect(cell.X - 1, cell.Y - 1, (int)Math.Round(cell.Width * CropWidth), (int)Math.Round(cell.Height * CropHeight)));
            var digits = ExtractDigits(crop, out var digitCount, out var signatures);
            if (digits is null) continue; // no number drawn: stack of 1 (or not stackable)
            // the game always uses the same font: compare each glyph with known digits first (OCR misses lone digits)
            if (DigitTemplates.TryRead(signatures, out var known)) { c.StackSize = known; continue; }
            var big = Upscale(digits, Scale);
            if (TryParseCount(await RecognizeAsync(Pad(big, 30)), digitCount, out var n)) { c.StackSize = n; continue; }
            // Windows OCR often skips a lone digit; three copies side by side ("3  3  3") are read reliably.
            // The copies may come back merged ("333"), so keep only as many digits as blobs were found.
            var text = string.Concat(await RecognizeWordsAsync(Pad(Repeat(big, 3, big.Width), 30)));
            if (TryParseCount(text, digitCount, out n)) c.StackSize = n;
        }
    }

    private async Task<string> RecognizeAsync(PixelImage image)
    {
        await DumpAsync(image);
        using var bitmap = ImageCodec.ToSoftwareBitmap(image);
        return (await _engine.RecognizeAsync(bitmap)).Text;
    }

    private async Task<List<string>> RecognizeWordsAsync(PixelImage image)
    {
        await DumpAsync(image);
        using var bitmap = ImageCodec.ToSoftwareBitmap(image);
        var result = await _engine.RecognizeAsync(bitmap);
        return result.Lines.SelectMany(l => l.Words).OrderBy(w => w.BoundingRect.X).Select(w => w.Text).ToList();
    }

    private int _dumpIndex;

    private async Task DumpAsync(PixelImage image)
    {
        if (DebugDirectory is null) return;
        Directory.CreateDirectory(DebugDirectory);
        await ImageCodec.SavePngAsync(image, Path.Combine(DebugDirectory, $"ocr-{Interlocked.Increment(ref _dumpIndex):000}.png"));
    }

    private static PixelImage Repeat(PixelImage src, int times, int gap)
    {
        var w = src.Width * times + gap * (times - 1);
        var dst = new byte[w * src.Height * 4];
        Array.Fill(dst, (byte)255);
        for (var t = 0; t < times; t++) Blit(src, dst, w, t * (src.Width + gap), 0);
        return new PixelImage(w, src.Height, dst);
    }

    /// <summary>Parses the first <paramref name="digitCount"/> digits (0 = all of the first number).</summary>
    internal static bool TryParseCount(string? text, int digitCount, out int count)
    {
        count = 0;
        if (string.IsNullOrWhiteSpace(text)) return false;
        var cleaned = text.Replace('O', '0').Replace('o', '0').Replace('I', '1').Replace('l', '1').Replace('|', '1').Replace('i', '1');
        var m = Digits().Match(cleaned);
        if (!m.Success) return false;
        var value = m.Value;
        if (digitCount > 0)
        {
            if (value.Length < digitCount) return false;
            value = value[..digitCount];
        }
        return int.TryParse(value, out count) && count is > 0 and < 100_000;
    }

    /// <summary>
    /// Keeps only the stack number: near-white pixels (the game draws it white with a dark outline), grouped into
    /// connected blobs; a digit is a blob of digit height whose top is near the top of the cell, and the number is
    /// the chain of such blobs starting at the left edge. Returns black-on-white glyphs, or null if there is no number.
    /// </summary>
    internal static PixelImage? ExtractDigits(PixelImage src, out int digitCount) => ExtractDigits(src, out digitCount, out _);

    internal static PixelImage? ExtractDigits(PixelImage src, out int digitCount, out List<string> signatures)
    {
        digitCount = 0;
        signatures = [];
        int w = src.Width, h = src.Height;
        var on = new bool[w * h];
        for (var i = 0; i < on.Length; i++)
        {
            int b = src.Bgra[i * 4], g = src.Bgra[i * 4 + 1], r = src.Bgra[i * 4 + 2];
            var max = Math.Max(r, Math.Max(g, b));
            on[i] = max > 200 && max - Math.Min(r, Math.Min(g, b)) < 45;
        }

        var label = new int[w * h];
        var blobs = new List<(int X0, int X1, int Y0, int Y1, List<int> Pixels)>();
        var stack = new Stack<int>();
        for (var start = 0; start < on.Length; start++)
        {
            if (!on[start] || label[start] != 0) continue;
            var id = blobs.Count + 1;
            var pixels = new List<int>();
            int x0 = w, x1 = 0, y0 = h, y1 = 0;
            label[start] = id;
            stack.Push(start);
            while (stack.Count > 0)
            {
                var p = stack.Pop();
                pixels.Add(p);
                int px = p % w, py = p / w;
                x0 = Math.Min(x0, px); x1 = Math.Max(x1, px); y0 = Math.Min(y0, py); y1 = Math.Max(y1, py);
                for (var dy = -1; dy <= 1; dy++)
                for (var dx = -1; dx <= 1; dx++)
                {
                    int nx = px + dx, ny = py + dy;
                    if (nx < 0 || ny < 0 || nx >= w || ny >= h) continue;
                    var q = ny * w + nx;
                    if (on[q] && label[q] == 0) { label[q] = id; stack.Push(q); }
                }
            }
            blobs.Add((x0, x1, y0, y1, pixels));
        }

        // Digit height scales with the cell: ~19% of the cell height (10 px in a 52 px cell).
        var cellH = h / CropHeight;
        double minH = cellH * 0.12, maxH = cellH * 0.26, maxTop = cellH * 0.18, maxGap = cellH * 0.12, maxStart = cellH * 0.30;
        var candidates = blobs.Where(b => b.Y1 - b.Y0 + 1 >= minH && b.Y1 - b.Y0 + 1 <= maxH && b.Y0 <= maxTop && b.X1 - b.X0 + 1 <= maxH)
                              .OrderBy(b => b.X0).ToList();
        var chain = new List<(int X0, int X1, int Y0, int Y1, List<int> Pixels)>();
        foreach (var b in candidates)
        {
            if (chain.Count == 0) { if (b.X0 <= maxStart) chain.Add(b); continue; }
            if (b.X0 - chain[^1].X1 <= maxGap) chain.Add(b);
            else break;
        }
        if (chain.Count == 0) return null;
        digitCount = chain.Count;
        foreach (var b in chain) signatures.Add(DigitTemplates.Signature(b.Pixels, w, b.X0, b.X1, b.Y0, b.Y1));

        int cx0 = chain.Min(b => b.X0) - 2, cx1 = chain.Max(b => b.X1) + 2, cy0 = chain.Min(b => b.Y0) - 2, cy1 = chain.Max(b => b.Y1) + 2;
        int ow = cx1 - cx0 + 1, oh = cy1 - cy0 + 1;
        var dst = new byte[ow * oh * 4];
        Array.Fill(dst, (byte)255);
        foreach (var p in chain.SelectMany(b => b.Pixels))
        {
            var o = ((p / w - cy0) * ow + (p % w - cx0)) * 4;
            dst[o] = dst[o + 1] = dst[o + 2] = 0;
        }
        return new PixelImage(ow, oh, dst);
    }

    private static PixelImage Pad(PixelImage src, int margin)
    {
        var w = src.Width + 2 * margin;
        var h = src.Height + 2 * margin;
        var dst = new byte[w * h * 4];
        Array.Fill(dst, (byte)255);
        Blit(src, dst, w, margin, margin);
        return new PixelImage(w, h, dst);
    }

    private static void Blit(PixelImage src, byte[] dst, int dstWidth, int x, int y)
    {
        for (var row = 0; row < src.Height; row++)
            Buffer.BlockCopy(src.Bgra, row * src.Stride, dst, ((y + row) * dstWidth + x) * 4, src.Stride);
    }

    /// <summary>Bilinear upscale (OCR is much better on larger glyphs).</summary>
    internal static PixelImage Upscale(PixelImage src, int factor)
    {
        var w = src.Width * factor;
        var h = src.Height * factor;
        var dst = new byte[w * h * 4];
        for (var y = 0; y < h; y++)
        {
            var fy = Math.Max(0, (y + 0.5) / factor - 0.5);
            var y0 = Math.Min((int)fy, src.Height - 1);
            var y1 = Math.Min(y0 + 1, src.Height - 1);
            var ty = fy - y0;
            for (var x = 0; x < w; x++)
            {
                var fx = Math.Max(0, (x + 0.5) / factor - 0.5);
                var x0 = Math.Min((int)fx, src.Width - 1);
                var x1 = Math.Min(x0 + 1, src.Width - 1);
                var tx = fx - x0;
                for (var c = 0; c < 4; c++)
                {
                    double p00 = src.Bgra[(y0 * src.Width + x0) * 4 + c], p01 = src.Bgra[(y0 * src.Width + x1) * 4 + c];
                    double p10 = src.Bgra[(y1 * src.Width + x0) * 4 + c], p11 = src.Bgra[(y1 * src.Width + x1) * 4 + c];
                    var v = (p00 * (1 - tx) + p01 * tx) * (1 - ty) + (p10 * (1 - tx) + p11 * tx) * ty;
                    dst[(y * w + x) * 4 + c] = (byte)Math.Clamp(v, 0, 255);
                }
            }
        }
        return new PixelImage(w, h, dst);
    }
}
