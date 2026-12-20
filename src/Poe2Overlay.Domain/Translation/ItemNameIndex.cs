using System.Text.Json;
using System.Text.Json.Serialization;
using Poe2Overlay.Domain.Text;

namespace Poe2Overlay.Domain.Translation;

public sealed record ItemNameEntry(string Name, string RefName, string Namespace, string? TradeTag, string? UniqueBase, string? Icon = null, int Width = 1, int Height = 1);

/// <summary>
/// Localized name → English reference name, built from Exiled Exchange 2's items.ndjson
/// (each record carries the client-language "name" and the English "refName").
/// </summary>
public sealed class ItemNameIndex
{
    public const string NsItem = "ITEM";
    public const string NsUnique = "UNIQUE";
    public const string NsGem = "GEM";

    private readonly Dictionary<string, List<ItemNameEntry>> _byName;
    private readonly List<(string Key, ItemNameEntry Entry)> _itemBasesLongestFirst;

    public string Language { get; }
    public int Count { get; }

    /// <summary>Every entry (all namespaces), e.g. to build the icon library.</summary>
    public IEnumerable<ItemNameEntry> Entries => _byName.Values.SelectMany(l => l);

    private ItemNameIndex(string language, IEnumerable<ItemNameEntry> entries)
    {
        Language = language;
        _byName = new Dictionary<string, List<ItemNameEntry>>(StringComparer.Ordinal);
        var count = 0;
        foreach (var e in entries)
        {
            var key = TextNormalizer.Normalize(e.Name);
            if (key.Length == 0) continue;
            if (!_byName.TryGetValue(key, out var list)) _byName[key] = list = [];
            if (!list.Any(x => x.RefName == e.RefName && x.Namespace == e.Namespace)) { list.Add(e); count++; }
        }
        Count = count;
        _itemBasesLongestFirst = _byName
            .SelectMany(kv => kv.Value.Where(e => e.Namespace == NsItem).Select(e => (kv.Key, e)))
            .OrderByDescending(x => x.Key.Length)
            .ToList();
    }

    /// <summary>Exact (normalized) lookup. Prefers <paramref name="preferredNamespace"/> when a name exists in several.</summary>
    public bool TryFind(string name, string? preferredNamespace, out ItemNameEntry entry)
    {
        entry = null!;
        if (!_byName.TryGetValue(TextNormalizer.Normalize(name), out var list) || list.Count == 0) return false;
        entry = (preferredNamespace is null ? null : list.FirstOrDefault(e => e.Namespace == preferredNamespace)) ?? list[0];
        return true;
    }

    public bool TryFindInNamespace(string name, string ns, out ItemNameEntry entry)
    {
        entry = null!;
        if (!_byName.TryGetValue(TextNormalizer.Normalize(name), out var list)) return false;
        var found = list.FirstOrDefault(e => e.Namespace == ns);
        if (found is null) return false;
        entry = found;
        return true;
    }

    /// <summary>Longest base-type name contained in a magic item's name line ("Esmeralda Picotante do Prolongamento" → "Esmeralda").</summary>
    public ItemNameEntry? FindContainedBase(string line)
    {
        var key = " " + TextNormalizer.Normalize(line) + " ";
        foreach (var (k, e) in _itemBasesLongestFirst)
            if (key.Contains(" " + k + " ", StringComparison.Ordinal)) return e;
        return null;
    }

    public static ItemNameIndex Load(string language, string ndjsonPath)
    {
        using var stream = File.OpenRead(ndjsonPath);
        return Load(language, stream);
    }

    public static ItemNameIndex Load(string language, Stream ndjson)
    {
        var entries = new List<ItemNameEntry>();
        using var reader = new StreamReader(ndjson);
        while (reader.ReadLine() is { } line)
        {
            if (string.IsNullOrWhiteSpace(line)) continue;
            var rec = JsonSerializer.Deserialize<Record>(line);
            if (rec?.Name is null || rec.RefName is null || rec.Namespace is null) continue;
            var icon = rec.Icon is { Length: > 0 } and not "%NOT_FOUND%" ? rec.Icon : null;
            entries.Add(new ItemNameEntry(rec.Name, rec.RefName, rec.Namespace, rec.TradeTag, rec.Unique?.Base, icon, rec.W ?? 1, rec.H ?? 1));
        }
        return new ItemNameIndex(language, entries);
    }

    private sealed class Record
    {
        [JsonPropertyName("name")] public string? Name { get; set; }
        [JsonPropertyName("refName")] public string? RefName { get; set; }
        [JsonPropertyName("namespace")] public string? Namespace { get; set; }
        [JsonPropertyName("tradeTag")] public string? TradeTag { get; set; }
        [JsonPropertyName("unique")] public UniqueInfo? Unique { get; set; }
        [JsonPropertyName("icon")] public string? Icon { get; set; }
        [JsonPropertyName("w")] public int? W { get; set; }
        [JsonPropertyName("h")] public int? H { get; set; }
    }

    private sealed class UniqueInfo
    {
        [JsonPropertyName("base")] public string? Base { get; set; }
    }
}
