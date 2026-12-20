using System.Net;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json;

namespace Poe2Overlay.Pricing;

/// <summary>
/// GET with an on-disk cache: fresh entries are served without a request, stale ones are revalidated
/// with If-None-Match (poe.ninja is ETag-based), and on network failure the last copy is used.
/// </summary>
public sealed class HttpDiskCache
{
    private readonly HttpClient _http;
    private readonly string _dir;

    public HttpDiskCache(HttpClient http, string directory)
    {
        _http = http;
        _dir = directory;
        Directory.CreateDirectory(_dir);
    }

    public async Task<string> GetStringAsync(string url, TimeSpan maxAge, CancellationToken ct = default)
    {
        var key = Convert.ToHexString(SHA256.HashData(Encoding.UTF8.GetBytes(url)))[..24];
        var bodyPath = Path.Combine(_dir, key + ".json");
        var metaPath = Path.Combine(_dir, key + ".meta");
        var meta = ReadMeta(metaPath);
        var hasBody = File.Exists(bodyPath);

        if (hasBody && meta is not null && DateTimeOffset.UtcNow - meta.FetchedAt < maxAge)
            return await File.ReadAllTextAsync(bodyPath, ct);

        using var req = new HttpRequestMessage(HttpMethod.Get, url);
        if (hasBody && meta?.ETag is { Length: > 0 } etag) req.Headers.TryAddWithoutValidation("If-None-Match", etag);

        try
        {
            using var resp = await _http.SendAsync(req, ct);
            if (resp.StatusCode == HttpStatusCode.NotModified && hasBody)
            {
                WriteMeta(metaPath, new Meta(url, meta?.ETag, DateTimeOffset.UtcNow));
                return await File.ReadAllTextAsync(bodyPath, ct);
            }
            resp.EnsureSuccessStatusCode();
            var body = await resp.Content.ReadAsStringAsync(ct);
            await File.WriteAllTextAsync(bodyPath, body, ct);
            WriteMeta(metaPath, new Meta(url, resp.Headers.ETag?.ToString(), DateTimeOffset.UtcNow));
            return body;
        }
        catch (Exception) when (hasBody && !ct.IsCancellationRequested)
        {
            return await File.ReadAllTextAsync(bodyPath, ct); // offline: stale copy beats nothing
        }
    }

    private static Meta? ReadMeta(string path)
    {
        try { return File.Exists(path) ? JsonSerializer.Deserialize<Meta>(File.ReadAllText(path)) : null; }
        catch (JsonException) { return null; }
    }

    private static void WriteMeta(string path, Meta meta) => File.WriteAllText(path, JsonSerializer.Serialize(meta));

    private sealed record Meta(string Url, string? ETag, DateTimeOffset FetchedAt);
}
