using System.Text.Json;
using System.Text.Json.Serialization;

namespace Poe2Overlay.Pricing;

public sealed record EconomyLeague(
    [property: JsonPropertyName("id")] string Id,
    [property: JsonPropertyName("name")] string Name);

/// <summary>
/// Client for poe.ninja's documented PoE2 economy API. No credentials. Requests are sequential and cached;
/// PoE2 data only changes about once an hour, so there is no point polling faster than the cache age.
/// </summary>
public sealed class PoeNinjaClient
{
    public const string BaseUrl = "https://poe.ninja/poe2/api/economy";

    /// <summary>Exchange (stackable) categories: currency, runes, Expedition, essences, omens...</summary>
    public static readonly string[] ExchangeTypes =
    [
        "Currency", "Fragments", "Abyss", "UncutGems", "LineageSupportGems", "Essences", "SoulCores", "Idols",
        "Runes", "Ritual", "Expedition", "Delirium", "Breach", "Verisium", "Forgemarks",
    ];

    /// <summary>Stash item categories (uniques and tablets).</summary>
    public static readonly string[] ItemTypes =
    [
        "UniqueWeapons", "UniqueArmours", "UniqueAccessories", "UniqueFlasks", "UniqueCharms", "UniqueJewels",
        "UniqueSanctumRelics", "UniqueTablets", "PrecursorTablets",
    ];

    private readonly HttpDiskCache _cache;

    public PoeNinjaClient(HttpDiskCache cache) => _cache = cache;

    public static HttpClient CreateHttpClient(string userAgent)
    {
        var http = new HttpClient(new HttpClientHandler { AutomaticDecompression = System.Net.DecompressionMethods.All })
        {
            Timeout = TimeSpan.FromSeconds(20),
        };
        http.DefaultRequestHeaders.UserAgent.ParseAdd(userAgent);
        return http;
    }

    public async Task<IReadOnlyList<EconomyLeague>> GetLeaguesAsync(CancellationToken ct = default)
    {
        var json = await _cache.GetStringAsync($"{BaseUrl}/leagues", TimeSpan.FromHours(6), ct);
        return JsonSerializer.Deserialize<List<EconomyLeague>>(json) ?? [];
    }

    /// <summary>The first entry is the current temporary challenge league.</summary>
    public async Task<string> GetCurrentLeagueAsync(CancellationToken ct = default)
    {
        var leagues = await GetLeaguesAsync(ct);
        return leagues.Count > 0 ? leagues[0].Id : throw new InvalidOperationException("poe.ninja não retornou nenhuma liga.");
    }

    public async Task<PriceBook> LoadPriceBookAsync(string league, TimeSpan maxAge, IProgress<string>? progress = null, CancellationToken ct = default)
    {
        var book = new PriceBook(league);
        var q = Uri.EscapeDataString(league);
        var errors = new List<string>();

        foreach (var type in ExchangeTypes)
        {
            progress?.Report($"poe.ninja: {type}");
            try { book.AddExchangeOverview(type, await _cache.GetStringAsync($"{BaseUrl}/exchange/current/overview?league={q}&type={type}", maxAge, ct)); }
            catch (Exception ex) when (ex is HttpRequestException or JsonException or InvalidDataException or TaskCanceledException && !ct.IsCancellationRequested)
            { errors.Add($"{type}: {ex.Message}"); }
        }
        foreach (var type in ItemTypes)
        {
            progress?.Report($"poe.ninja: {type}");
            try { book.AddItemOverview(type, await _cache.GetStringAsync($"{BaseUrl}/stash/current/item/overview?league={q}&type={type}", maxAge, ct)); }
            catch (Exception ex) when (ex is HttpRequestException or JsonException or InvalidDataException or TaskCanceledException && !ct.IsCancellationRequested)
            { errors.Add($"{type}: {ex.Message}"); }
        }

        if (book.StackableCount == 0 && book.UniqueCount == 0)
            throw new InvalidOperationException($"Nenhum preço carregado para a liga \"{league}\". {string.Join("; ", errors)}");
        foreach (var e in errors) progress?.Report("aviso: " + e);
        book.FetchedAt = DateTimeOffset.UtcNow;
        return book;
    }
}
