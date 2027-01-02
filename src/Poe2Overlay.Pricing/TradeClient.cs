using System.Globalization;
using System.Net;
using System.Text;
using System.Text.Json;
using System.Text.Json.Nodes;
using Poe2Overlay.Domain.Trade;

namespace Poe2Overlay.Pricing;

/// <summary>A rare item to price: its base (English) and the modifiers recognized as trade stats.</summary>
/// <param name="MapBonuses">Waystones: trade map filter id → the item's value.</param>
public sealed record RareQuery(string BaseTypeEnglish, IReadOnlyList<ModStat> Mods, int UnrecognizedLines,
    IReadOnlyDictionary<string, int>? MapBonuses = null);

/// <summary>What the trade site has for sale that looks like the item.</summary>
/// <param name="PricesDivine">Asking prices of the cheapest listings, ascending, in Divine.</param>
/// <param name="ModsUsed">How many of the item's mods each listing must have (the rest may differ).</param>
public sealed record TradeEstimate(int Total, IReadOnlyList<double> PricesDivine, int ModsUsed, int ModsSearched, string SearchUrl)
{
    /// <summary>Median of the cheapest few: one troll or mistyped listing does not set the price.</summary>
    /// (lower median: with an even count, the cheaper of the two middle prices.)
    public double? Typical
    {
        get
        {
            var cheapest = PricesDivine.OrderBy(p => p).Take(5).ToList();
            return cheapest.Count == 0 ? null : cheapest[(cheapest.Count - 1) / 2];
        }
    }
    public double? Cheapest => PricesDivine.Count == 0 ? null : PricesDivine[0];
}

/// <summary>
/// The official trade site (pathofexile.com/trade2): one search + one fetch per key press. Respects the site's
/// rate-limit headers and backs off after a 429. Never touches the game.
/// </summary>
public sealed class TradeClient
{
    public const string Site = "https://www.pathofexile.com";
    private const int MaxFilters = 6;
    private const double ValueSlack = 0.85; // a listing with 85% of each value still counts as "similar"

    private readonly HttpClient _http;
    private readonly object _gate = new();
    private DateTimeOffset _blockedUntil = DateTimeOffset.MinValue;

    public TradeClient(HttpClient http) => _http = http;

    /// <summary>Null when the site asked us to wait; the text says how long.</summary>
    public string? Blocked =>
        BlockedFor is var left && left > TimeSpan.Zero ? $"O site de trade pediu uma pausa: tente em {Math.Ceiling(left.TotalSeconds):0} s." : null;

    /// <summary>How long until the site may be asked again (zero = now).</summary>
    public TimeSpan BlockedFor
    {
        get
        {
            lock (_gate)
            {
                var left = _blockedUntil - DateTimeOffset.UtcNow;
                return left > TimeSpan.Zero ? left : TimeSpan.Zero;
            }
        }
    }

    public async Task<TradeEstimate> EstimateAsync(RareQuery query, string league, PriceBook book, CancellationToken ct = default)
    {
        if (Blocked is { } wait) throw new TradeBusyException(wait);

        // most valuable-looking first: explicit mods with numbers; at most MaxFilters
        var mods = query.Mods.Where(m => m.Kind is not (ModKind.Implicit or ModKind.Rune or ModKind.Enchant))
                             .DistinctBy(m => m.TradeId).Take(MaxFilters).ToList();
        var need = mods.Count <= 2 ? mods.Count : mods.Count - 1;

        var (id, total, ids) = await SearchAsync(BuildQuery(query.BaseTypeEnglish, mods, need, query.MapBonuses), league, ct);
        if (total == 0 && query.MapBonuses is { Count: > 0 } && Blocked is null)
            (id, total, ids) = await SearchAsync(BuildQuery(query.BaseTypeEnglish, mods, need, query.MapBonuses, 0.6), league, ct);
        if (total == 0 && need >= 3 && Blocked is null)
        {
            need--; // nothing that close: allow one more mod to differ (second and last search)
            (id, total, ids) = await SearchAsync(BuildQuery(query.BaseTypeEnglish, mods, need), league, ct);
        }

        var url = $"{Site}/trade2/search/poe2/{Uri.EscapeDataString(league)}/{id}";
        if (ids.Count == 0) return new TradeEstimate(total, [], need, mods.Count, url);

        var prices = await FetchPricesAsync(id, ids.Take(10).ToList(), book, ct);
        return new TradeEstimate(total, prices, need, mods.Count, url);
    }

    /// <summary>A gem by name, any level: what the cheapest ones that can be bought right now cost.</summary>
    public async Task<TradeEstimate> EstimateGemAsync(string gem, string league, PriceBook book, CancellationToken ct = default)
    {
        if (Blocked is { } wait) throw new TradeBusyException(wait);
        var (id, total, ids) = await SearchAsync(BuildGemQuery(gem), league, ct);
        var url = $"{Site}/trade2/search/poe2/{Uri.EscapeDataString(league)}/{id}";
        var prices = ids.Count == 0 ? [] : await FetchPricesAsync(id, ids.Take(10).ToList(), book, ct);
        return new TradeEstimate(total, prices, 0, 0, url);
    }

    internal static JsonObject BuildGemQuery(string gem) => new()
    {
        ["query"] = new JsonObject
        {
            ["status"] = new JsonObject { ["option"] = "securable" },
            ["type"] = gem,
            ["stats"] = new JsonArray(),
        },
        ["sort"] = new JsonObject { ["price"] = "asc" },
    };

    internal static JsonObject BuildQuery(string baseType, IReadOnlyList<ModStat> mods, int need,
        IReadOnlyDictionary<string, int>? mapBonuses = null, double bonusSlack = ValueSlack)
    {
        var filters = new JsonArray();
        foreach (var m in mods)
        {
            var f = new JsonObject { ["id"] = m.TradeId };
            if (m.Value is { } v && v != 0)
            {
                // higher is better → at least 85%; lower is better → at most 115% (negative values flip)
                // rounded towards "easier to match" (down for a min, up for a max); small values keep one decimal
                var raw = v * (m.Better < 0 ? 2 - ValueSlack : ValueSlack);
                var step = Math.Abs(v) < 10 ? 10.0 : 1.0;
                var bound = (m.Better < 0 ? Math.Ceiling(raw * step) : Math.Floor(raw * step)) / step;
                f["value"] = m.Better < 0 ? new JsonObject { ["max"] = bound } : new JsonObject { ["min"] = bound };
            }
            filters.Add(f);
        }
        var stats = new JsonArray();
        if (filters.Count > 0)
            stats.Add(new JsonObject { ["type"] = "count", ["value"] = new JsonObject { ["min"] = need }, ["filters"] = filters });

        var itemFilters = new JsonObject
        {
            ["type_filters"] = new JsonObject { ["filters"] = new JsonObject { ["rarity"] = new JsonObject { ["option"] = "nonunique" } } },
        };
        if (mapBonuses is { Count: > 0 })
            itemFilters["map_filters"] = new JsonObject
            {
                ["filters"] = new JsonObject(mapBonuses.Select(b =>
                    KeyValuePair.Create<string, JsonNode?>(b.Key, new JsonObject { ["min"] = (int)Math.Floor(b.Value * bonusSlack) }))),
            };

        return new JsonObject
        {
            ["query"] = new JsonObject
            {
                ["status"] = new JsonObject { ["option"] = "online" },
                ["type"] = baseType,
                ["stats"] = stats,
                ["filters"] = itemFilters,
            },
            ["sort"] = new JsonObject { ["price"] = "asc" },
        };
    }

    private async Task<(string Id, int Total, List<string> Ids)> SearchAsync(JsonObject query, string league, CancellationToken ct)
    {
        var body = query.ToJsonString();
        using var req = new HttpRequestMessage(HttpMethod.Post, $"{Site}/api/trade2/search/poe2/{Uri.EscapeDataString(league)}")
        {
            Content = new StringContent(body, Encoding.UTF8, "application/json"),
        };
        using var res = await _http.SendAsync(req, ct);
        Track(res);
        if (res.StatusCode == HttpStatusCode.TooManyRequests) throw new TradeBusyException(Blocked ?? "O site de trade pediu uma pausa.");
        var json = await res.Content.ReadAsStringAsync(ct);
        if (!res.IsSuccessStatusCode) throw new HttpRequestException($"trade: HTTP {(int)res.StatusCode} {Truncate(json)}");
        using var doc = JsonDocument.Parse(json);
        var root = doc.RootElement;
        var ids = root.TryGetProperty("result", out var r) ? r.EnumerateArray().Select(x => x.GetString()!).ToList() : [];
        var total = root.TryGetProperty("total", out var t) ? t.GetInt32() : ids.Count;
        return (root.GetProperty("id").GetString()!, total, ids);
    }

    private async Task<List<double>> FetchPricesAsync(string searchId, List<string> ids, PriceBook book, CancellationToken ct)
    {
        using var res = await _http.GetAsync($"{Site}/api/trade2/fetch/{string.Join(',', ids)}?query={searchId}", ct);
        Track(res);
        if (res.StatusCode == HttpStatusCode.TooManyRequests) throw new TradeBusyException(Blocked ?? "O site de trade pediu uma pausa.");
        res.EnsureSuccessStatusCode();
        using var doc = JsonDocument.Parse(await res.Content.ReadAsStringAsync(ct));
        var prices = new List<double>();
        foreach (var item in doc.RootElement.GetProperty("result").EnumerateArray())
        {
            if (item.ValueKind != JsonValueKind.Object || !item.TryGetProperty("listing", out var listing)
                || !listing.TryGetProperty("price", out var price) || price.ValueKind != JsonValueKind.Object) continue;
            var amount = price.GetProperty("amount").GetDouble();
            var currency = price.GetProperty("currency").GetString() ?? "";
            if (book.DivinePerUnit(currency) is { } perUnit) prices.Add(amount * perUnit);
        }
        prices.Sort();
        return prices;
    }

    /// <summary>
    /// X-Rate-Limit-Ip: "5:10:60,15:60:300" = max hits : window s : penalty s; X-Rate-Limit-Ip-State: "1:10:0" = hits so far.
    /// Stop one request before any limit, and honour Retry-After.
    /// </summary>
    private void Track(HttpResponseMessage res)
    {
        var until = DateTimeOffset.MinValue;
        if (res.Headers.RetryAfter?.Delta is { } delta) until = DateTimeOffset.UtcNow + delta;
        else if (res.StatusCode == HttpStatusCode.TooManyRequests) until = DateTimeOffset.UtcNow.AddSeconds(60);

        if (Header(res, "X-Rate-Limit-Ip") is { } rules && Header(res, "X-Rate-Limit-Ip-State") is { } state)
        {
            var r = rules.Split(',');
            var s = state.Split(',');
            for (var i = 0; i < Math.Min(r.Length, s.Length); i++)
            {
                var rule = r[i].Split(':');
                var st = s[i].Split(':');
                if (rule.Length < 2 || st.Length < 3) continue;
                var max = int.Parse(rule[0], CultureInfo.InvariantCulture);
                var window = int.Parse(rule[1], CultureInfo.InvariantCulture);
                var hits = int.Parse(st[0], CultureInfo.InvariantCulture);
                var penalty = int.Parse(st[2], CultureInfo.InvariantCulture);
                if (penalty > 0) until = Max(until, DateTimeOffset.UtcNow.AddSeconds(penalty));
                else if (hits >= max - 1) until = Max(until, DateTimeOffset.UtcNow.AddSeconds(window));
            }
        }
        if (until > DateTimeOffset.UtcNow) lock (_gate) _blockedUntil = Max(_blockedUntil, until);
    }

    private static string? Header(HttpResponseMessage res, string name) =>
        res.Headers.TryGetValues(name, out var v) ? v.FirstOrDefault() : null;

    private static DateTimeOffset Max(DateTimeOffset a, DateTimeOffset b) => a > b ? a : b;
    private static string Truncate(string s) => s.Length > 200 ? s[..200] : s;
}

public sealed class TradeBusyException(string message) : Exception(message);
