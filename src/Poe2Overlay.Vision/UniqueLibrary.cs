using Poe2Overlay.Core.Capture;
using Poe2Overlay.Pricing;

namespace Poe2Overlay.Vision;

/// <param name="Names">Uniques drawn with this icon (almost always one), with the base type each one has.</param>
public sealed record UniqueIcon(IReadOnlyList<(string Name, string Base)> Names, int Width, int Height, string Url);

/// <summary>
/// Icons of the unique items, any size. The list ships with the app (data/unique-icons.tsv, made by
/// tools/sync-unique-icons.ps1); the pictures are downloaded once from the official CDN into the same cache as the others.
/// </summary>
public sealed class UniqueLibrary
{
    private readonly Dictionary<(int W, int H), List<(UniqueIcon Icon, UniqueFeature Feature)>> _bySize;

    private UniqueLibrary(IEnumerable<(UniqueIcon Icon, UniqueFeature Feature)> icons) =>
        _bySize = icons.GroupBy(i => (i.Icon.Width, i.Icon.Height)).ToDictionary(g => g.Key, g => g.ToList());

    public static string DefaultListPath => Path.Combine(AppContext.BaseDirectory, "data", "unique-icons.tsv");

    public int Count => _bySize.Values.Sum(l => l.Count);

    internal IReadOnlyList<(UniqueIcon Icon, UniqueFeature Feature)> OfSize(int width, int height) =>
        _bySize.TryGetValue((width, height), out var l) ? l : [];

    /// <summary>One line per name: name, base type, width, height, icon URL (tab separated; '#' = comment).</summary>
    public static IReadOnlyList<UniqueIcon> ReadList(string path) =>
        File.ReadLines(path)
            .Where(l => l.Length > 0 && l[0] != '#')
            .Select(l => l.Split('\t'))
            .GroupBy(f => f[4])
            .Select(g => new UniqueIcon(g.Select(f => (f[0], f[1])).ToList(), int.Parse(g.First()[2]), int.Parse(g.First()[3]), g.Key))
            .ToList();

    public static async Task<UniqueLibrary> LoadAsync(HttpClient http, string cacheDirectory, IProgress<string>? progress = null, CancellationToken ct = default)
    {
        Directory.CreateDirectory(cacheDirectory);
        using var gate = new SemaphoreSlim(4);
        var downloaded = 0;
        var loaded = await Task.WhenAll(ReadList(DefaultListPath).Select(async icon =>
        {
            var path = IconLibrary.CachePath(cacheDirectory, icon.Url);
            await gate.WaitAsync(ct);
            try
            {
                if (!File.Exists(path))
                {
                    var bytes = await http.GetByteArrayAsync(icon.Url, ct);
                    await File.WriteAllBytesAsync(path, bytes, ct);
                    Interlocked.Increment(ref downloaded);
                }
                return (Icon: icon, Feature: (UniqueFeature?)UniqueFeature.FromIcon(await ImageCodec.LoadAsync(path), icon.Width, icon.Height));
            }
            catch (Exception ex) when (ex is HttpRequestException or IOException or TaskCanceledException && !ct.IsCancellationRequested
                                       || ex is System.Runtime.InteropServices.COMException)
            {
                progress?.Report($"aviso: ícone de {icon.Names[0].Name}: {ex.Message}");
                return (Icon: icon, Feature: null);
            }
            finally { gate.Release(); }
        }));
        var library = new UniqueLibrary(loaded.Where(l => l.Feature is not null).Select(l => (l.Icon, l.Feature!)));
        progress?.Report($"ícones de únicos: {library.Count} ({downloaded} baixados agora)");
        return library;
    }

    /// <summary>For tests: a library from already-built icons.</summary>
    internal static UniqueLibrary FromIcons(IEnumerable<(UniqueIcon Icon, UniqueFeature Feature)> icons) => new(icons);
}

/// <summary>Colour fingerprint of an icon that covers several cells; opaque pixels only, without the two framed corners.</summary>
public sealed class UniqueFeature
{
    /// <summary>Samples per cell side.</summary>
    internal const int N = 12;

    /// <summary>Pixels per cell in the CDN pictures. An icon narrower than its cells is drawn centred, not stretched.</summary>
    private const int NativeCell = 47;

    private readonly int[] _indices;
    private readonly float[] _vector;

    private UniqueFeature(int[] indices, float[] vector) { _indices = indices; _vector = vector; }

    public static UniqueFeature FromIcon(PixelImage icon, int width, int height)
    {
        int tw = width * N, th = height * N, cw = width * NativeCell, ch = height * NativeCell;
        int offX = (cw - icon.Width) / 2, offY = (ch - icon.Height) / 2;
        var canvas = new byte[cw * ch * 4];
        for (var y = 0; y < icon.Height; y++)
        for (var x = 0; x < icon.Width; x++)
        {
            int cx = x + offX, cy = y + offY;
            if (cx < 0 || cy < 0 || cx >= cw || cy >= ch) continue;
            Buffer.BlockCopy(icon.Bgra, (y * icon.Width + x) * 4, canvas, (cy * cw + cx) * 4, 4);
        }
        var (rgb, alpha) = Sample(new PixelImage(cw, ch, canvas), 0, 0, cw, ch, tw, th, weighted: true);

        const int corner = N / 4;
        var idx = new List<int>();
        for (var y = 0; y < th; y++)
        for (var x = 0; x < tw; x++)
        {
            var framed = x < corner && y < corner || x >= tw - corner && y >= th - corner;
            if (alpha[y * tw + x] > 0.6f && !framed) idx.Add(y * tw + x);
        }
        var v = new float[idx.Count * 3];
        for (var k = 0; k < idx.Count; k++)
            for (var c = 0; c < 3; c++) v[k * 3 + c] = rgb[idx[k] * 3 + c];
        var mean = v.Length == 0 ? 0 : v.Average();
        var norm = Math.Sqrt(v.Sum(x => (double)(x - mean) * (x - mean)));
        for (var k = 0; k < v.Length; k++) v[k] = norm < 1e-6 ? 0 : (float)((v[k] - mean) / norm);
        return new UniqueFeature(idx.ToArray(), v);
    }

    /// <summary>Normalized cross-correlation in [-1, 1] with a region sampled at the same size.</summary>
    public double Score(float[] region)
    {
        if (_indices.Length < 20) return -1;
        double sum = 0, squares = 0, dot = 0;
        for (var k = 0; k < _indices.Length; k++)
        {
            var o = _indices[k] * 3;
            for (var c = 0; c < 3; c++)
            {
                double p = region[o + c];
                sum += p;
                squares += p * p;
                dot += p * _vector[k * 3 + c]; // the vector has zero mean, so the region's own mean cancels out
            }
        }
        var variance = squares - sum * sum / _vector.Length;
        return variance <= 1e-6 ? -1 : dot / Math.Sqrt(variance);
    }

    /// <summary>Box-filter downsample of a rectangle (clamped to the image) to tw×th RGB samples.</summary>
    internal static (float[] Rgb, float[] Alpha) Sample(PixelImage img, double left, double top, double width, double height, int tw, int th, bool weighted = false)
    {
        var rgb = new float[tw * th * 3];
        var alpha = new float[tw * th];
        for (var ty = 0; ty < th; ty++)
        {
            var y0 = Math.Clamp((int)Math.Round(top + ty * height / th), 0, img.Height - 1);
            var y1 = Math.Clamp((int)Math.Round(top + (ty + 1) * height / th), y0 + 1, img.Height);
            for (var tx = 0; tx < tw; tx++)
            {
                var x0 = Math.Clamp((int)Math.Round(left + tx * width / tw), 0, img.Width - 1);
                var x1 = Math.Clamp((int)Math.Round(left + (tx + 1) * width / tw), x0 + 1, img.Width);
                double r = 0, g = 0, b = 0, a = 0;
                for (var y = y0; y < y1; y++)
                for (var x = x0; x < x1; x++)
                {
                    var o = (y * img.Width + x) * 4;
                    var w = weighted ? img.Bgra[o + 3] / 255.0 : 1;
                    b += img.Bgra[o] * w; g += img.Bgra[o + 1] * w; r += img.Bgra[o + 2] * w; a += w;
                }
                var t = ty * tw + tx;
                var div = a > 1e-6 ? a : 1;
                rgb[t * 3] = (float)(r / div); rgb[t * 3 + 1] = (float)(g / div); rgb[t * 3 + 2] = (float)(b / div);
                alpha[t] = (float)(a / ((x1 - x0) * (y1 - y0)));
            }
        }
        return (rgb, alpha);
    }
}
