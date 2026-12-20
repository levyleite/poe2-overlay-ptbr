using System.Runtime.InteropServices.WindowsRuntime;
using Poe2Overlay.Core.Capture;
using Windows.Graphics.Imaging;
using Windows.Storage.Streams;

namespace Poe2Overlay.Vision;

/// <summary>PNG/JPEG decode and PNG encode through the Windows imaging API (WinRT).</summary>
public static class ImageCodec
{
    public static async Task<PixelImage> DecodeAsync(byte[] data)
    {
        using var stream = new InMemoryRandomAccessStream();
        await stream.WriteAsync(data.AsBuffer());
        stream.Seek(0);
        var decoder = await BitmapDecoder.CreateAsync(stream);
        var pixels = await decoder.GetPixelDataAsync(
            BitmapPixelFormat.Bgra8, BitmapAlphaMode.Straight, new BitmapTransform(),
            ExifOrientationMode.IgnoreExifOrientation, ColorManagementMode.DoNotColorManage);
        return new PixelImage((int)decoder.PixelWidth, (int)decoder.PixelHeight, pixels.DetachPixelData());
    }

    public static async Task<PixelImage> LoadAsync(string path) => await DecodeAsync(await File.ReadAllBytesAsync(path));

    public static async Task SavePngAsync(PixelImage image, string path)
    {
        using var stream = new InMemoryRandomAccessStream();
        var encoder = await BitmapEncoder.CreateAsync(BitmapEncoder.PngEncoderId, stream);
        encoder.SetPixelData(BitmapPixelFormat.Bgra8, BitmapAlphaMode.Ignore, (uint)image.Width, (uint)image.Height, 96, 96, image.Bgra);
        await encoder.FlushAsync();
        var bytes = new byte[stream.Size];
        stream.Seek(0);
        await stream.ReadAsync(bytes.AsBuffer(), (uint)bytes.Length, InputStreamOptions.None);
        await File.WriteAllBytesAsync(path, bytes);
    }

    public static SoftwareBitmap ToSoftwareBitmap(PixelImage image) =>
        SoftwareBitmap.CreateCopyFromBuffer(image.Bgra.AsBuffer(), BitmapPixelFormat.Bgra8, image.Width, image.Height, BitmapAlphaMode.Premultiplied);
}
