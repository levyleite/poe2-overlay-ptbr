using System.Runtime.InteropServices;

namespace Poe2Overlay.Core.Capture;

/// <summary>
/// Compliant screen read: ONE frame of a screen region per manual key press (ADR-002).
/// Only a hotkey handler may call <see cref="CaptureOnce"/>. Requires the game in windowed/borderless mode.
/// </summary>
public static class ScreenCapture
{
    public static PixelImage CaptureOnce(PixelRect region)
    {
        if (region.Width <= 0 || region.Height <= 0) throw new ArgumentException("Região vazia.", nameof(region));

        var screenDc = GetDC(0);
        var memDc = CreateCompatibleDC(screenDc);
        var bmi = new BITMAPINFO
        {
            biSize = Marshal.SizeOf<BITMAPINFO>(),
            biWidth = region.Width,
            biHeight = -region.Height, // top-down
            biPlanes = 1,
            biBitCount = 32,
        };
        var dib = CreateDIBSection(screenDc, ref bmi, 0, out var bits, 0, 0);
        try
        {
            if (dib == 0) throw new InvalidOperationException("CreateDIBSection falhou.");
            var old = SelectObject(memDc, dib);
            if (!BitBlt(memDc, 0, 0, region.Width, region.Height, screenDc, region.X, region.Y, SRCCOPY))
                throw new InvalidOperationException($"BitBlt falhou ({Marshal.GetLastWin32Error()}).");
            SelectObject(memDc, old);

            var buffer = new byte[region.Width * region.Height * 4];
            Marshal.Copy(bits, buffer, 0, buffer.Length);
            for (var i = 3; i < buffer.Length; i += 4) buffer[i] = 255; // BitBlt leaves alpha undefined
            return new PixelImage(region.Width, region.Height, buffer);
        }
        finally
        {
            if (dib != 0) DeleteObject(dib);
            DeleteDC(memDc);
            ReleaseDC(0, screenDc);
        }
    }

    private const uint SRCCOPY = 0x00CC0020;

    [StructLayout(LayoutKind.Sequential)]
    private struct BITMAPINFO
    {
        public int biSize;
        public int biWidth;
        public int biHeight;
        public short biPlanes;
        public short biBitCount;
        public int biCompression;
        public int biSizeImage;
        public int biXPelsPerMeter;
        public int biYPelsPerMeter;
        public int biClrUsed;
        public int biClrImportant;
        public int bmiColors;
    }

    [DllImport("user32.dll")] private static extern nint GetDC(nint hwnd);
    [DllImport("user32.dll")] private static extern int ReleaseDC(nint hwnd, nint hdc);
    [DllImport("gdi32.dll")] private static extern nint CreateCompatibleDC(nint hdc);
    [DllImport("gdi32.dll")] private static extern bool DeleteDC(nint hdc);
    [DllImport("gdi32.dll")] private static extern nint SelectObject(nint hdc, nint obj);
    [DllImport("gdi32.dll")] private static extern bool DeleteObject(nint obj);
    [DllImport("gdi32.dll", SetLastError = true)]
    private static extern bool BitBlt(nint hdcDest, int x, int y, int w, int h, nint hdcSrc, int sx, int sy, uint rop);
    [DllImport("gdi32.dll")]
    private static extern nint CreateDIBSection(nint hdc, ref BITMAPINFO bmi, uint usage, out nint bits, nint section, uint offset);
}
