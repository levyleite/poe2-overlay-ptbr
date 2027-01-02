using System.Text.Json;
using System.Text.Json.Serialization;
using Poe2Overlay.Domain.Text;

namespace Poe2Overlay.Pricing;

public sealed record StackablePrice(string Id, string Name, string Category, double DivineValue, double Volume);

public sealed record UniquePrice(string Name, string BaseType, string Category, double DivineValue, int ListingCount, bool Corrupted, string? Variant);

/// <summary>All prices for one league, keyed by English name. Values are in Divine Orbs (poe.ninja's primary currency).</summary>
public sealed class PriceBook
{
    private readonly Dictionary<string, StackablePrice> _stackables = new(StringComparer.Ordinal);
    private readonly Dictionary<string, List<UniquePrice>> _uniques = new(StringComparer.Ordinal);

    public PriceBook(string league) => League = league;

    public string League { get; }
    public DateTimeOffset FetchedAt { get; set; } = DateTimeOffset.UtcNow;
    public double ExaltedPerDivine { get; private set; }
    public double ChaosPerDivine { get; private set; }
    public int StackableCount => _stackables.Count;

    /// <summary>English names of every priced stackable (for fuzzy matching OCR text).</summary>
    public IEnumerable<string> StackableNames => _stackables.Values.Select(p => p.Name);
    public int UniqueCount => _uniques.Values.Sum(l => l.Count);

    /// <summary>Value in Divine of one unit of a trade-site currency id ("exalted", "divine", "chaos", "alch"...).</summary>
    public double? DivinePerUnit(string tradeCurrencyId)
    {
        switch (tradeCurrencyId)
        {
            case "divine": return 1;
            case "exalted": return ExaltedPerDivine > 0 ? 1 / ExaltedPerDivine : null;
            case "chaos": return ChaosPerDivine > 0 ? 1 / ChaosPerDivine : null;
        }
        return _stackables.Values.FirstOrDefault(p => p.Id == tradeCurrencyId)?.DivineValue is { } v and > 0 ? v : null;
    }

    public bool TryGetStackable(string englishName, out StackablePrice price) =>
        _stackables.TryGetValue(TextNormalizer.Normalize(englishName), out price!);

    /// <summary>Best match for a unique: same base if known, uncorrupted first, then the most listed variant.</summary>
    public bool TryGetUnique(string englishName, string? englishBase, bool corrupted, out UniquePrice price)
    {
        price = null!;
        if (!_uniques.TryGetValue(TextNormalizer.Normalize(englishName), out var list) || list.Count == 0) return false;
        IEnumerable<UniquePrice> candidates = list;
        if (englishBase is not null)
        {
            var sameBase = list.Where(u => string.Equals(u.BaseType, englishBase, StringComparison.OrdinalIgnoreCase)).ToList();
            if (sameBase.Count > 0) candidates = sameBase;
        }
        price = candidates
            .OrderBy(u => u.Corrupted != corrupted)
            .ThenBy(u => u.Variant is not null)
            .ThenByDescending(u => u.ListingCount)
            .First();
        return true;
    }

    /// <summary>A non-unique tablet by base; poe.ninja's variant is the rarity ("Normal", "Magic", "Rare").</summary>
    public bool TryGetTablet(string englishBase, string rarity, out UniquePrice price)
    {
        price = _uniques.GetValueOrDefault(TextNormalizer.Normalize(englishBase))?.FirstOrDefault(u => u.Variant == rarity)!;
        return price is not null;
    }

    public void AddExchangeOverview(string category, string json)
    {
        var dto = JsonSerializer.Deserialize<ExchangeDto>(json) ?? throw new InvalidDataException($"poe.ninja {category}: resposta vazia");
        ReadRates(dto.Core);
        var names = (dto.Items ?? []).Where(i => i.Id is not null && i.Name is not null).GroupBy(i => i.Id!).ToDictionary(g => g.Key, g => g.First().Name!);
        foreach (var line in dto.Lines ?? [])
        {
            if (line.Id is null || !names.TryGetValue(line.Id, out var name)) continue;
            _stackables[TextNormalizer.Normalize(name)] = new StackablePrice(line.Id, name, category, line.PrimaryValue, line.VolumePrimaryValue);
        }
        // The primary currency (divine) is not listed as a line of its own.
        if (dto.Core?.Primary is { } primary && dto.Core.Items?.FirstOrDefault(i => i.Id == primary)?.Name is { } primaryName)
            _stackables.TryAdd(TextNormalizer.Normalize(primaryName), new StackablePrice(primary, primaryName, category, 1.0, 0));
    }

    public void AddItemOverview(string category, string json)
    {
        var dto = JsonSerializer.Deserialize<ItemOverviewDto>(json) ?? throw new InvalidDataException($"poe.ninja {category}: resposta vazia");
        ReadRates(dto.Core);
        foreach (var line in dto.Lines ?? [])
        {
            if (line.Name is null) continue;
            var key = TextNormalizer.Normalize(line.Name);
            if (!_uniques.TryGetValue(key, out var list)) _uniques[key] = list = [];
            list.Add(new UniquePrice(line.Name, line.BaseType ?? "", category, line.PrimaryValue, line.ListingCount, line.Corrupted, line.Variant));
        }
    }

    /// <summary>
    /// Every overview carries its own snapshot of the rates and they differ slightly. The first one wins
    /// (Currency is loaded first), so Exalted Orb itself always converts back to ~1 Ex.
    /// </summary>
    private void ReadRates(CoreDto? core)
    {
        if (core?.Rates is null) return;
        if (ExaltedPerDivine <= 0 && core.Rates.TryGetValue("exalted", out var ex) && ex > 0) ExaltedPerDivine = ex;
        if (ChaosPerDivine <= 0 && core.Rates.TryGetValue("chaos", out var c) && c > 0) ChaosPerDivine = c;
    }

    private sealed class CoreDto
    {
        [JsonPropertyName("items")] public List<ItemDto>? Items { get; set; }
        [JsonPropertyName("rates")] public Dictionary<string, double>? Rates { get; set; }
        [JsonPropertyName("primary")] public string? Primary { get; set; }
    }

    private sealed class ItemDto
    {
        [JsonPropertyName("id")] public string? Id { get; set; }
        [JsonPropertyName("name")] public string? Name { get; set; }
    }

    private sealed class ExchangeDto
    {
        [JsonPropertyName("core")] public CoreDto? Core { get; set; }
        [JsonPropertyName("items")] public List<ItemDto>? Items { get; set; }
        [JsonPropertyName("lines")] public List<ExchangeLineDto>? Lines { get; set; }
    }

    private sealed class ExchangeLineDto
    {
        [JsonPropertyName("id")] public string? Id { get; set; }
        [JsonPropertyName("primaryValue")] public double PrimaryValue { get; set; }
        [JsonPropertyName("volumePrimaryValue")] public double VolumePrimaryValue { get; set; }
    }

    private sealed class ItemOverviewDto
    {
        [JsonPropertyName("core")] public CoreDto? Core { get; set; }
        [JsonPropertyName("lines")] public List<ItemLineDto>? Lines { get; set; }
    }

    private sealed class ItemLineDto
    {
        [JsonPropertyName("name")] public string? Name { get; set; }
        [JsonPropertyName("baseType")] public string? BaseType { get; set; }
        [JsonPropertyName("variant")] public string? Variant { get; set; }
        [JsonPropertyName("primaryValue")] public double PrimaryValue { get; set; }
        [JsonPropertyName("listingCount")] public int ListingCount { get; set; }
        [JsonPropertyName("corrupted")] public bool Corrupted { get; set; }
    }
}
