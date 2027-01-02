using System.Globalization;
using System.Text.Json;
using System.Text.RegularExpressions;
using Poe2Overlay.Domain.Text;

namespace Poe2Overlay.Domain.Trade;

/// <summary>Where a modifier comes from; the trade site has a separate stat id for each.</summary>
public enum ModKind { Explicit, Implicit, Rune, Enchant, Crafted, Fractured, Desecrated }

/// <summary>What the item is, for stats that differ by item type ("local" armour on armour, "global" elsewhere).</summary>
/// <param name="EnglishClass">Item class in English, e.g. "Body Armours".</param>
public sealed record ItemContext(bool IsArmour, bool IsWeapon, string? EnglishClass)
{
    public static readonly ItemContext Unknown = new(false, false, null);

    public bool Is(string test) => test switch
    {
        "ARMOUR" => IsArmour,
        "WEAPON" => IsWeapon,
        _ => EnglishClass is not null && EnglishClass.StartsWith(test, StringComparison.OrdinalIgnoreCase),
    };
}

/// <summary>One item modifier recognized as a trade-site stat.</summary>
/// <param name="Value">Average of the line's numbers (e.g. "Adds 10 to 20" → 15), sign-adjusted; null if none.</param>
/// <param name="Better">1 = higher is better, -1 = lower is better, 0 = neither.</param>
public sealed record ModStat(string Line, string Ref, string TradeId, ModKind Kind, double? Value, int Better);

/// <summary>
/// Modifier text → trade stat id, from Exiled Exchange 2's stats.ndjson (MIT). Each language file has the same
/// stats with matchers in that language ("Escudo de energia aumentado em #%" / "#% increased Energy Shield").
/// </summary>
public sealed partial class StatIndex
{
    private sealed record Entry(string Ref, Dictionary<string, string> Ids, bool Negate, double? FixedValue, int Better, string? Test);

    // several entries per template when the stat depends on the item type; checked in order, Test null = default
    private readonly Dictionary<string, List<Entry>> _byTemplate = new(StringComparer.Ordinal);

    public string Language { get; }
    public int Count => _byTemplate.Count;

    private StatIndex(string language) => Language = language;

    public static StatIndex Load(string language, string path)
    {
        var index = new StatIndex(language);
        foreach (var line in File.ReadLines(path))
        {
            if (string.IsNullOrWhiteSpace(line)) continue;
            using var doc = JsonDocument.Parse(line);
            var root = doc.RootElement;
            if (root.TryGetProperty("resolve", out var resolve) && root.TryGetProperty("stats", out var group))
            {
                // "select": stats[i] applies when the item matches test[i] (null = anything)
                var tests = resolve.TryGetProperty("test", out var t) && t.ValueKind == JsonValueKind.Array
                    ? t.EnumerateArray().Select(x => x.ValueKind == JsonValueKind.String ? x.GetString() : null).ToList()
                    : [];
                var i = 0;
                foreach (var stat in group.EnumerateArray())
                    index.Add(stat, i < tests.Count ? tests[i++] : null);
                continue;
            }
            index.Add(root, null);
        }
        return index;
    }

    private void Add(JsonElement root, string? test)
    {
        {
            if (!root.TryGetProperty("trade", out var trade) || trade.ValueKind != JsonValueKind.Object
                || !trade.TryGetProperty("ids", out var idsEl) || idsEl.ValueKind != JsonValueKind.Object) return;
            var ids = new Dictionary<string, string>(StringComparer.Ordinal);
            foreach (var kind in idsEl.EnumerateObject())
                if (kind.Value.ValueKind == JsonValueKind.Array && kind.Value.GetArrayLength() > 0)
                    ids[kind.Name] = kind.Value[0].GetString()!;
            if (ids.Count == 0) return;
            var reference = root.GetProperty("ref").GetString() ?? "";
            var better = root.TryGetProperty("better", out var b) && b.ValueKind == JsonValueKind.Number ? b.GetInt32() : 0;
            foreach (var m in root.GetProperty("matchers").EnumerateArray())
            {
                var s = m.GetProperty("string").GetString();
                if (string.IsNullOrEmpty(s)) continue;
                var negate = m.TryGetProperty("negate", out var n) && n.ValueKind == JsonValueKind.True;
                double? fixedValue = m.TryGetProperty("value", out var v) && v.ValueKind == JsonValueKind.Number ? v.GetDouble() : null;
                var key = Key(s);
                if (!_byTemplate.TryGetValue(key, out var list)) _byTemplate[key] = list = [];
                if (list.Any(e => e.Test == test)) continue; // first definition wins
                list.Add(new Entry(reference, ids, negate, fixedValue, better, test));
            }
        }
    }

    // "+30", "-5", "13.5", "1,5" (pt decimal)
    [GeneratedRegex(@"[+-]?\d+(?:[.,]\d+)?")]
    private static partial Regex Number();

    // ranges from the advanced copy: "13(6-16)%"
    [GeneratedRegex(@"\(\s*-?\d+(?:[.,]\d+)?\s*[-–]\s*-?\d+(?:[.,]\d+)?\s*\)")]
    private static partial Regex Range();

    // trailing source marker: "(implicit)", "(rune)", "(implícito)" ...
    [GeneratedRegex(@"\s*\((?<w>[^()\d]+)\)\s*$")]
    private static partial Regex Marker();

    // advanced copy: "Players are periodically Cursed with Temporal Chains — Unscalable Value"
    [GeneratedRegex(@"\s+—\s+[^—]*$")]
    private static partial Regex CopyNote();

    private static readonly Dictionary<string, ModKind> Markers = new(StringComparer.Ordinal)
    {
        ["implicit"] = ModKind.Implicit, ["implicito"] = ModKind.Implicit,
        ["rune"] = ModKind.Rune, ["runa"] = ModKind.Rune, ["augmented"] = ModKind.Rune,
        ["enchant"] = ModKind.Enchant, ["enchanted"] = ModKind.Enchant, ["melhoria"] = ModKind.Enchant, ["encantamento"] = ModKind.Enchant,
        ["crafted"] = ModKind.Crafted, ["criado"] = ModKind.Crafted, ["criou"] = ModKind.Crafted,
        ["fractured"] = ModKind.Fractured, ["rompido"] = ModKind.Fractured,
        ["desecrated"] = ModKind.Desecrated, ["profanado"] = ModKind.Desecrated,
    };

    /// <summary>Recognizes one modifier line, or null (properties, flavour text, unknown mods).</summary>
    public ModStat? Match(string rawLine, ItemContext? item = null)
    {
        item ??= ItemContext.Unknown;
        var line = rawLine.Trim();
        if (line.Length == 0 || line.StartsWith('{')) return null; // advanced-copy header
        line = CopyNote().Replace(line, "");
        var kind = ModKind.Explicit;
        var marker = Marker().Match(line);
        if (marker.Success)
        {
            if (!Markers.TryGetValue(TextNormalizer.Normalize(marker.Groups["w"].Value), out kind)) return null;
            line = line[..marker.Index];
        }
        line = Range().Replace(line, "");

        if (Find(line) is not var (entries, numbers)) return null;
        var e = entries.FirstOrDefault(x => x.Test is not null && item.Is(x.Test))
                ?? entries.FirstOrDefault(x => x.Test is null) ?? entries[^1];

        var kindKey = kind.ToString().ToLowerInvariant();
        if (!e.Ids.TryGetValue(kindKey, out var id)) return null;
        double? value = e.FixedValue ?? (numbers.Count > 0 ? numbers.Average() : null);
        if (value is not null && e.Negate) value = -value;
        return new ModStat(rawLine.Trim(), e.Ref, id, kind, value, e.Better);
    }

    /// <summary>
    /// Some templates have a fixed number in the text ("up to 100%", "4 Abismos adicionais"), so each number of the
    /// line is tried both as written and as "#"; the template with the most fixed numbers is the most specific.
    /// </summary>
    private (List<Entry> Entries, List<double> Numbers)? Find(string line)
    {
        var found = Number().Matches(line);
        var count = found.Count;
        IEnumerable<int> masks = count <= 4
            ? Enumerable.Range(0, 1 << count).OrderByDescending(m => System.Numerics.BitOperations.PopCount((uint)m))
            : [0];
        foreach (var literal in masks)
        {
            var i = 0;
            var template = Number().Replace(line, m => (literal >> i++ & 1) == 1 ? m.Value : "#");
            if (_byTemplate.TryGetValue(Key(template), out var entries))
                return (entries, found.Where((_, n) => (literal >> n & 1) == 0).Select(m => ParseNumber(m.Value)).ToList());
        }
        return null;
    }

    private static double ParseNumber(string s) =>
        double.Parse(s.Replace(',', '.').TrimStart('+'), NumberStyles.Float | NumberStyles.AllowLeadingSign, CultureInfo.InvariantCulture);

    // the stat files write "#" without the sign ("# to maximum Life"); the game writes "+30 to maximum Life"
    private static string Key(string template) => TextNormalizer.Normalize(template.Replace("+#", "#").Replace("-#", "#"));
}
