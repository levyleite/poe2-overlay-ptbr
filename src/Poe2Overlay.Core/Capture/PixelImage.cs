namespace Poe2Overlay.Core.Capture;

public readonly record struct PixelRect(int X, int Y, int Width, int Height)
{
    public int Right => X + Width;
    public int Bottom => Y + Height;

    public PixelRect Union(PixelRect o)
    {
        int x = Math.Min(X, o.X), y = Math.Min(Y, o.Y);
        return new PixelRect(x, y, Math.Max(Right, o.Right) - x, Math.Max(Bottom, o.Bottom) - y);
    }

    /// <summary>The same rectangle relative to the top-left corner of <paramref name="origin"/>.</summary>
    public PixelRect RelativeTo(PixelRect origin) => new(X - origin.X, Y - origin.Y, Width, Height);
}

/// <summary>32-bit BGRA image in memory (top-down rows, alpha in byte 3).</summary>
public sealed class PixelImage
{
    public PixelImage(int width, int height, byte[] bgra)
    {
        if (bgra.Length < width * height * 4) throw new ArgumentException("Buffer menor que a imagem.", nameof(bgra));
        Width = width;
        Height = height;
        Bgra = bgra;
    }

    public int Width { get; }
    public int Height { get; }
    public byte[] Bgra { get; }
    public int Stride => Width * 4;

    public PixelImage Crop(PixelRect r)
    {
        var x0 = Math.Clamp(r.X, 0, Width);
        var y0 = Math.Clamp(r.Y, 0, Height);
        var x1 = Math.Clamp(r.Right, x0, Width);
        var y1 = Math.Clamp(r.Bottom, y0, Height);
        var w = x1 - x0;
        var h = y1 - y0;
        var dst = new byte[w * h * 4];
        for (var y = 0; y < h; y++)
            Buffer.BlockCopy(Bgra, ((y0 + y) * Width + x0) * 4, dst, y * w * 4, w * 4);
        return new PixelImage(w, h, dst);
    }
}
