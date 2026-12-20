using Poe2Overlay.Domain.Localization;

namespace Poe2Overlay.Domain.Items;

/// <summary>
/// Parses the text the game puts on the clipboard for Ctrl+C / Ctrl+Alt+C.
/// The language is detected from the "Item Class:" header, so pt-BR and English clients both work.
/// </summary>
public sealed class ItemTextParser
{
    public const string SectionSeparator = "--------";

    private readonly IReadOnlyList<ClientStrings> _languages;

    public ItemTextParser(IEnumerable<ClientStrings> languages)
    {
        _languages = languages.ToList();
        if (_languages.Count == 0) throw new ArgumentException("At least one language is required.", nameof(languages));
    }

    public bool TryParse(string? text, out ItemModel item, out string? error)
    {
        item = null!;
        error = null;
        if (string.IsNullOrWhiteSpace(text)) { error = "Clipboard vazio."; return false; }

        var lines = text.Replace("\r\n", "\n").Replace('\r', '\n').Split('\n').Select(l => l.Trim()).ToList();
        while (lines.Count > 0 && lines[0].Length == 0) lines.RemoveAt(0);
        if (lines.Count == 0) { error = "Clipboard vazio."; return false; }

        var strings = _languages.FirstOrDefault(s => s.ItemClass.Length > 0 && lines[0].StartsWith(s.ItemClass, StringComparison.Ordinal));
        if (strings is null) { error = "O texto copiado não parece um item do Path of Exile 2."; return false; }

        var sections = SplitSections(lines);
        var header = sections[0];

        string? itemClass = null;
        var rarity = ItemRarity.Unknown;
        var nameLines = new List<string>();
        foreach (var line in header)
        {
            if (line.StartsWith(strings.ItemClass, StringComparison.Ordinal)) itemClass = line[strings.ItemClass.Length..].Trim();
            else if (line.StartsWith(strings.Rarity, StringComparison.Ordinal)) rarity = ParseRarity(strings, line[strings.Rarity.Length..].Trim());
            else nameLines.Add(line);
        }

        if (nameLines.Count == 0) { error = "Não encontrei o nome do item no texto copiado."; return false; }

        int? itemLevel = null, gemLevel = null, quality = null, maxStack = null;
        var stack = 1;
        var corrupted = false;
        var mods = new List<string>();

        var requirements = strings["REQUIREMENTS"];
        foreach (var line in sections.Skip(1)
                     // "Requisitos:" lists "Nível: 64" too; it is the character requirement, not a gem level.
                     .Where(s => requirements.Length == 0 || !s[0].StartsWith(requirements, StringComparison.Ordinal))
                     .SelectMany(s => s))
        {
            if (TryValue(line, strings.ItemLevel, out var v)) itemLevel = FirstInt(v);
            else if (TryValue(line, strings.StackSize, out v)) (stack, maxStack) = ParseStack(v);
            else if (gemLevel is null && TryValue(line, strings.GemLevel, out v)) gemLevel = FirstInt(v);
            else if (TryValue(line, strings.Quality, out v)) quality = FirstInt(v);
            else if (strings.Corrupted.Length > 0 && line == strings.Corrupted) corrupted = true;
            else mods.Add(line);
        }

        item = new ItemModel
        {
            Language = strings.Language,
            ItemClass = itemClass,
            Rarity = rarity,
            Name = nameLines[0],
            BaseType = nameLines.Count > 1 ? nameLines[1] : null,
            ItemLevel = itemLevel,
            GemLevel = gemLevel,
            Quality = quality,
            StackSize = stack,
            MaxStackSize = maxStack,
            Corrupted = corrupted,
            ModLines = mods,
            RawText = text,
        };
        return true;
    }

    private static List<List<string>> SplitSections(List<string> lines)
    {
        var sections = new List<List<string>> { new() };
        foreach (var line in lines)
        {
            if (line == SectionSeparator) { sections.Add(new()); continue; }
            if (line.Length > 0) sections[^1].Add(line);
        }
        return sections.Where((s, i) => i == 0 || s.Count > 0).ToList();
    }

    private static ItemRarity ParseRarity(ClientStrings s, string value)
    {
        (string Key, ItemRarity Rarity)[] map =
        [
            ("RARITY_NORMAL", ItemRarity.Normal), ("RARITY_MAGIC", ItemRarity.Magic), ("RARITY_RARE", ItemRarity.Rare),
            ("RARITY_UNIQUE", ItemRarity.Unique), ("RARITY_GEM", ItemRarity.Gem), ("RARITY_CURRENCY", ItemRarity.Currency),
            ("RARITY_DIVCARD", ItemRarity.DivinationCard), ("RARITY_QUEST", ItemRarity.Quest),
        ];
        foreach (var (key, rarity) in map)
            if (s.TryGet(key, out var text) && string.Equals(text, value, StringComparison.OrdinalIgnoreCase)) return rarity;
        return ItemRarity.Unknown;
    }

    private static bool TryValue(string line, string prefix, out string value)
    {
        if (prefix.Length > 0 && line.StartsWith(prefix, StringComparison.Ordinal))
        {
            value = line[prefix.Length..].Trim();
            return true;
        }
        value = string.Empty;
        return false;
    }

    /// <summary>"12/20", "1.234/5.000" (pt thousands) or "1,234/5,000" (en).</summary>
    internal static (int Stack, int? Max) ParseStack(string value)
    {
        var parts = value.Split('/');
        var stack = DigitsOnly(parts[0]) ?? 1;
        int? max = parts.Length > 1 ? DigitsOnly(parts[1]) : null;
        return (stack, max);
    }

    /// <summary>First integer in the value: "+20% (augmented)" → 20, "20 (Máx)" → 20.</summary>
    internal static int? FirstInt(string value)
    {
        var start = -1;
        for (var i = 0; i < value.Length; i++)
        {
            if (char.IsAsciiDigit(value[i])) { if (start < 0) start = i; }
            else if (start >= 0) return int.Parse(value[start..i]);
        }
        return start >= 0 ? int.Parse(value[start..]) : null;
    }

    private static int? DigitsOnly(string value)
    {
        var digits = new string(value.TakeWhile(c => c != '(').Where(char.IsAsciiDigit).ToArray());
        return digits.Length > 0 && int.TryParse(digits, out var n) ? n : null;
    }
}
