using Poe2Overlay.Core.Capture;

namespace Poe2Overlay.Vision;

/// <summary>
/// Small (N×N) colour fingerprint of an icon, compared with normalized cross-correlation.
/// Only the icon's opaque pixels count, and the top-left corner (where the game draws the stack size) is ignored.
/// </summary>
public sealed class IconFeature
{
    public const int N = 24;

    /// <summary>Fraction of the cell (from the top-left) covered by the stack-size number.</summary>
    internal const double StackRegionWidth = 0.45, StackRegionHeight = 0.32;

    private readonly int[] _indices;   // masked pixel indices (0..N*N-1)
    private readonly float[] _vector;  // zero-mean, unit-norm R,G,B values over the mask

    private IconFeature(int[] indices, float[] vector)
    {
        _indices = indices;
        _vector = vector;
    }

    public int MaskSize => _indices.Length;

    public static IconFeature FromIcon(PixelImage icon)
    {
        var (r, g, b, a) = Downsample(icon, withAlpha: true);
        var idx = new List<int>();
        for (var i = 0; i < N * N; i++)
            if (a[i] > 0.6f && !InStackRegion(i)) idx.Add(i);

        var v = new float[idx.Count * 3];
        for (var k = 0; k < idx.Count; k++)
        {
            v[k * 3] = r[idx[k]];
            v[k * 3 + 1] = g[idx[k]];
            v[k * 3 + 2] = b[idx[k]];
        }
        Normalize(v);
        return new IconFeature(idx.ToArray(), v);
    }

    /// <summary>Downsampled RGB of a screen cell, to compare against many icons.</summary>
    public static CellSample Sample(PixelImage cell)
    {
        var (r, g, b, _) = Downsample(cell, withAlpha: false);
        return new CellSample(r, g, b);
    }

    /// <summary>Normalized cross-correlation in [-1, 1]; 1 = identical up to brightness/contrast.</summary>
    public double Score(CellSample cell)
    {
        if (_indices.Length < 20) return -1;
        var n = _indices.Length * 3;
        double sum = 0;
        for (var k = 0; k < _indices.Length; k++)
        {
            var i = _indices[k];
            sum += cell.R[i] + cell.G[i] + cell.B[i];
        }
        var mean = sum / n;
        double dot = 0, norm = 0;
        for (var k = 0; k < _indices.Length; k++)
        {
            var i = _indices[k];
            double dr = cell.R[i] - mean, dg = cell.G[i] - mean, db = cell.B[i] - mean;
            dot += _vector[k * 3] * dr + _vector[k * 3 + 1] * dg + _vector[k * 3 + 2] * db;
            norm += dr * dr + dg * dg + db * db;
        }
        return norm <= 1e-6 ? -1 : dot / Math.Sqrt(norm);
    }

    private static bool InStackRegion(int i)
    {
        var x = i % N;
        var y = i / N;
        return x < N * StackRegionWidth && y < N * StackRegionHeight;
    }

    private static void Normalize(float[] v)
    {
        if (v.Length == 0) return;
        double mean = v.Average(x => (double)x);
        double norm = 0;
        for (var i = 0; i < v.Length; i++) { v[i] = (float)(v[i] - mean); norm += v[i] * v[i]; }
        norm = Math.Sqrt(norm);
        if (norm < 1e-6) return;
        for (var i = 0; i < v.Length; i++) v[i] = (float)(v[i] / norm);
    }

    /// <summary>Box-filter downsample to N×N. With alpha, colours are alpha-weighted.</summary>
    private static (float[] R, float[] G, float[] B, float[] A) Downsample(PixelImage img, bool withAlpha)
    {
        var r = new float[N * N];
        var g = new float[N * N];
        var b = new float[N * N];
        var a = new float[N * N];
        var px = img.Bgra;
        for (var ty = 0; ty < N; ty++)
        {
            var y0 = ty * img.Height / N;
            var y1 = Math.Max(y0 + 1, (ty + 1) * img.Height / N);
            for (var tx = 0; tx < N; tx++)
            {
                var x0 = tx * img.Width / N;
                var x1 = Math.Max(x0 + 1, (tx + 1) * img.Width / N);
                double sr = 0, sg = 0, sb = 0, sa = 0;
                var count = 0;
                for (var y = y0; y < y1; y++)
                for (var x = x0; x < x1; x++)
                {
                    var o = (y * img.Width + x) * 4;
                    var alpha = withAlpha ? px[o + 3] / 255.0 : 1.0;
                    sb += px[o] * alpha;
                    sg += px[o + 1] * alpha;
                    sr += px[o + 2] * alpha;
                    sa += alpha;
                    count++;
                }
                var t = ty * N + tx;
                var w = sa > 1e-6 ? sa : 1;
                r[t] = (float)(sr / w);
                g[t] = (float)(sg / w);
                b[t] = (float)(sb / w);
                a[t] = (float)(sa / count);
            }
        }
        return (r, g, b, a);
    }
}

public sealed record CellSample(float[] R, float[] G, float[] B)
{
    /// <summary>Mean luminance and its standard deviation (to tell empty cells apart).</summary>
    public (double Mean, double StdDev) Luminance()
    {
        var n = R.Length;
        double sum = 0, sq = 0;
        for (var i = 0; i < n; i++)
        {
            var l = 0.299 * R[i] + 0.587 * G[i] + 0.114 * B[i];
            sum += l;
            sq += l * l;
        }
        var mean = sum / n;
        return (mean, Math.Sqrt(Math.Max(0, sq / n - mean * mean)));
    }
}
