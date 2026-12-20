using System.Collections.Concurrent;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using Poe2Overlay.Domain.Text;
using Poe2Overlay.Domain.Translation;
using Poe2Overlay.Vision;

namespace Poe2Overlay.App;

/// <summary>Item and currency icons for the overlay, from the same CDN cache the inventory scanner uses.</summary>
internal sealed class ItemIcons
{
    private readonly Dictionary<string, string> _urlByName = new(StringComparer.Ordinal);
    private readonly ConcurrentDictionary<string, ImageSource?> _loaded = new(StringComparer.Ordinal);
    private readonly string _dir;

    public ItemIcons(ItemNameIndex english, string cacheDirectory)
    {
        _dir = cacheDirectory;
        foreach (var e in english.Entries)
            if (e.Icon is not null && e.Namespace is ItemNameIndex.NsItem or ItemNameIndex.NsUnique)
                _urlByName.TryAdd(TextNormalizer.Normalize(e.RefName), e.Icon);
    }

    public ImageSource? Currency(string currency) => Get(currency == "Div" ? "Divine Orb" : "Exalted Orb");

    /// <summary>Icon already on disk, or null.</summary>
    public ImageSource? Get(string? englishName)
    {
        if (englishName is null || !_urlByName.TryGetValue(TextNormalizer.Normalize(englishName), out var url)) return null;
        return _loaded.GetOrAdd(url, u => Load(IconLibrary.CachePath(_dir, u)));
    }

    /// <summary>Icon from disk, or downloaded now (e.g. a unique, which the scanner never caches).</summary>
    public async Task<ImageSource?> GetOrFetchAsync(string? englishName, HttpClient http)
    {
        var cached = Get(englishName);
        if (cached is not null || englishName is null) return cached;
        if (!_urlByName.TryGetValue(TextNormalizer.Normalize(englishName), out var url)) return null;
        try
        {
            var path = IconLibrary.CachePath(_dir, url);
            Directory.CreateDirectory(_dir);
            await File.WriteAllBytesAsync(path, await http.GetByteArrayAsync(url));
            _loaded.TryRemove(url, out _);
            return Get(englishName);
        }
        catch (Exception ex) when (ex is HttpRequestException or IOException or TaskCanceledException) { return null; }
    }

    private static ImageSource? Load(string path)
    {
        if (!File.Exists(path)) return null;
        try
        {
            var img = new BitmapImage();
            img.BeginInit();
            img.CacheOption = BitmapCacheOption.OnLoad;
            img.UriSource = new Uri(path);
            img.EndInit();
            img.Freeze();
            return img;
        }
        catch (Exception ex) when (ex is IOException or NotSupportedException or System.Runtime.InteropServices.COMException) { return null; }
    }
}
