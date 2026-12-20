using System.Text.Json;

namespace Poe2Overlay.Pricing;

/// <summary>
/// Reads the poe.ninja snapshots that the Supabase function "ninja-sync" stores every hour
/// (table ninja_snapshots, read-only for the publishable key). One request for all categories.
/// </summary>
public sealed class SupabasePriceSource
{
    private readonly HttpDiskCache _cache;
    private readonly string _rest;

    public SupabasePriceSource(HttpDiskCache cache, string projectUrl)
    {
        _cache = cache;
        _rest = projectUrl.TrimEnd('/') + "/rest/v1";
    }

    /// <summary>HttpClient that sends the publishable (or legacy anon) key on every request.</summary>
    public static HttpClient CreateHttpClient(string userAgent, string apiKey)
    {
        var http = PoeNinjaClient.CreateHttpClient(userAgent);
        http.DefaultRequestHeaders.Add("apikey", apiKey);
        if (apiKey.StartsWith("eyJ", StringComparison.Ordinal)) // legacy anon JWT also goes as Bearer
            http.DefaultRequestHeaders.Authorization = new System.Net.Http.Headers.AuthenticationHeaderValue("Bearer", apiKey);
        return http;
    }

    public async Task<string> GetCurrentLeagueAsync(CancellationToken ct = default)
    {
        var json = await _cache.GetStringAsync($"{_rest}/leagues?select=id&order=position.asc&limit=1", TimeSpan.FromHours(1), ct);
        using var doc = JsonDocument.Parse(json);
        return doc.RootElement.GetArrayLength() > 0
            ? doc.RootElement[0].GetProperty("id").GetString()!
            : throw new InvalidOperationException("O Supabase ainda não tem nenhuma liga sincronizada.");
    }

    public async Task<PriceBook> LoadPriceBookAsync(string league, TimeSpan maxAge, CancellationToken ct = default)
    {
        var url = $"{_rest}/ninja_snapshots?select=kind,category,payload,fetched_at&league=eq.{Uri.EscapeDataString(league)}";
        var json = await _cache.GetStringAsync(url, maxAge, ct);
        using var doc = JsonDocument.Parse(json);

        var rows = doc.RootElement.EnumerateArray()
            .Select(r => (Kind: r.GetProperty("kind").GetString(), Category: r.GetProperty("category").GetString()!,
                          Payload: r.GetProperty("payload").GetRawText(), FetchedAt: r.GetProperty("fetched_at").GetDateTimeOffset()))
            // Currency first: its rates are the reference (see PriceBook.ReadRates).
            .OrderByDescending(r => r.Kind == "exchange" && r.Category == "Currency")
            .ToList();
        if (rows.Count == 0) throw new InvalidOperationException($"O Supabase não tem preços para a liga \"{league}\".");

        var book = new PriceBook(league);
        foreach (var r in rows)
        {
            if (r.Kind == "exchange") book.AddExchangeOverview(r.Category, r.Payload);
            else book.AddItemOverview(r.Category, r.Payload);
        }
        book.FetchedAt = rows.Min(r => r.FetchedAt); // age of the data, not of the download
        return book;
    }
}
