using Poe2Overlay.Domain.Items;
using Poe2Overlay.Domain.Trade;
using Poe2Overlay.Domain.Translation;
using Poe2Overlay.Pricing;

namespace Poe2Overlay.Features.PriceCheck;

public enum PriceCheckStatus { Priced, NotPriced, Error }

public sealed record PriceCheckResult(
    PriceCheckStatus Status,
    string Title,
    string? EnglishName = null,
    string? UnitPrice = null,
    string? StackPrice = null,
    int StackSize = 1,
    string? Detail = null,
    double? UnitDivine = null,
    ItemRarity Rarity = ItemRarity.Unknown,
    string? PriceLabel = null,
    RareQuery? Trade = null,
    MapRating? Map = null);

/// <summary>Clipboard text → parsed item → English name → poe.ninja price.</summary>
public sealed class PriceCheckService
{
    private readonly ItemTextParser _parser;
    private readonly IReadOnlyDictionary<string, ItemNameIndex> _indexes;
    private readonly Func<PriceBook?> _book;
    private readonly IReadOnlyDictionary<string, StatIndex> _stats;

    public PriceCheckService(ItemTextParser parser, IEnumerable<ItemNameIndex> indexes, Func<PriceBook?> currentBook,
                             IEnumerable<StatIndex>? stats = null)
    {
        _parser = parser;
        _indexes = indexes.ToDictionary(i => i.Language);
        _book = currentBook;
        _stats = (stats ?? []).ToDictionary(s => s.Language);
    }

    public PriceCheckResult Check(string? clipboardText)
    {
        if (!_parser.TryParse(clipboardText, out var item, out var error))
            return new PriceCheckResult(PriceCheckStatus.Error, error ?? "Não consegui ler o item.");

        var book = _book();
        if (book is null) return new PriceCheckResult(PriceCheckStatus.Error, item.Name, Detail: "Os preços ainda estão carregando.");
        if (!_indexes.TryGetValue(item.Language, out var index))
            return new PriceCheckResult(PriceCheckStatus.Error, item.Name, Detail: $"Sem tabela de tradução para '{item.Language}'.");

        var result = item.Rarity switch
        {
            ItemRarity.Unique => CheckUnique(item, index, book),
            ItemRarity.Magic or ItemRarity.Rare when WaystoneBase(item, index) is { } waystone => CheckWaystone(item, waystone),
            ItemRarity.Rare => CheckRare(item, index),
            ItemRarity.Magic => TabletBase(item, index) is null ? CheckMagic(item, index) : CheckRare(item, index),
            ItemRarity.Normal when TabletBase(item, index) is { } tablet => CheckPlainTablet(item, tablet, book),
            _ => CheckStackable(item, index, book),
        };
        // unique tablets have one-off effects, outside the rated pool
        MapRating? rating = null;
        if (item.Rarity is ItemRarity.Magic or ItemRarity.Rare && _stats.TryGetValue(item.Language, out var stats))
            rating = TabletRater.IsTablet(result.EnglishName) ? TabletRater.Rate(item, stats, result.EnglishName!)
                : WaystoneRater.IsWaystone(result.EnglishName) ? WaystoneRater.Rate(item, stats) : null;
        return result with { Rarity = item.Rarity, Map = rating };
    }

    private static string? TabletBase(ItemModel item, ItemNameIndex index) =>
        index.FindContainedBase(item.BaseType ?? item.Name)?.RefName is { } name && TabletRater.IsTablet(name) ? name : null;

    private static string? WaystoneBase(ItemModel item, ItemNameIndex index)
    {
        var name = item.BaseType ?? item.Name;
        var en = index.TryFindInNamespace(name, ItemNameIndex.NsItem, out var b) ? b.RefName : index.FindContainedBase(name)?.RefName;
        return WaystoneRater.IsWaystone(en) ? en : null;
    }

    /// <summary>Waystones are bought for the drop bonuses in the header, so the search compares those, not the mods.</summary>
    private static PriceCheckResult CheckWaystone(ItemModel item, string enBase)
    {
        var s = WaystoneRater.ReadStats(item);
        // ids of the trade site; two of them kept the names of older properties
        var bonuses = new[] { ("map_iir", s.ItemRarity), ("map_packsize", s.PackSize), ("map_rare_monsters", s.MonsterRarity), ("map_magic_monsters", s.Effectiveness) }
            .Where(b => b.Item2 > 0).ToDictionary(b => b.Item1, b => b.Item2);
        return new PriceCheckResult(PriceCheckStatus.NotPriced, item.Name, enBase, Trade: new RareQuery(enBase, [], 0, bonuses),
            Detail: bonuses.Count == 0 ? "Procurando o mesmo tier no trade…" : "Procurando waystones com drop parecido no trade…");
    }

    /// <summary>A tablet without mods: poe.ninja lists these by base.</summary>
    private static PriceCheckResult CheckPlainTablet(ItemModel item, string enBase, PriceBook book)
    {
        if (!book.TryGetTablet(enBase, "Normal", out var price))
            return new PriceCheckResult(PriceCheckStatus.NotPriced, item.Name, enBase, Detail: "Tablet sem mods: sem preço no poe.ninja.");
        var few = price.ListingCount < 50 ? ", poucos: preço pouco confiável" : "";
        return Priced(item, enBase, price.DivineValue, book, $"Tablet sem mods · {price.ListingCount} anúncios{few}");
    }

    private static PriceCheckResult CheckUnique(ItemModel item, ItemNameIndex index, PriceBook book)
    {
        var enName = index.TryFindInNamespace(item.Name, ItemNameIndex.NsUnique, out var u) ? u.RefName : item.Name;
        string? enBase = null;
        if (item.BaseType is not null)
            enBase = index.TryFindInNamespace(item.BaseType, ItemNameIndex.NsItem, out var b) ? b.RefName : u?.UniqueBase;

        if (!book.TryGetUnique(enName, enBase, item.Corrupted, out var price))
            return new PriceCheckResult(PriceCheckStatus.NotPriced, item.Name, enName, Detail: "Único sem preço no poe.ninja (pouco negociado ou nome desconhecido).");

        var detail = $"{price.ListingCount} anúncios" + (price.Variant is null ? "" : $" · variante {price.Variant}") + (price.Corrupted ? " · corrompido" : item.Corrupted ? " · preço de não corrompido" : "");
        return Priced(item, enName, price.DivineValue, book, detail);
    }

    /// <summary>
    /// Rares are all different: the price comes from similar items for sale on the trade site. This only prepares the
    /// search (base + recognized mods); the caller runs it and fills the price with <see cref="WithTradeEstimate"/>.
    /// </summary>
    private PriceCheckResult CheckRare(ItemModel item, ItemNameIndex index)
    {
        var baseName = item.BaseType ?? item.Name;
        var enBase = index.TryFindInNamespace(baseName, ItemNameIndex.NsItem, out var b) ? b.RefName : index.FindContainedBase(baseName)?.RefName;
        if (enBase is null)
            return new PriceCheckResult(PriceCheckStatus.NotPriced, item.Name, item.BaseType, Detail: "Item raro: não reconheci a base do item.");
        if (!_stats.TryGetValue(item.Language, out var stats))
            return new PriceCheckResult(PriceCheckStatus.NotPriced, item.Name, enBase, Detail: "Item raro: tabela de modificadores ausente.");

        var context = TabletRater.IsTablet(enBase) ? TabletRater.ContextOf(enBase) : ContextOf(item);
        var mods = new List<ModStat>();
        var unknown = 0;
        foreach (var line in item.ModLines)
        {
            if (stats.Match(line, context) is { } m) mods.Add(m);
            else if (LooksLikeMod(line)) unknown++;
        }
        var searchable = mods.Count(m => m.Kind is not (ModKind.Implicit or ModKind.Rune or ModKind.Enchant));
        var query = new RareQuery(enBase, mods, unknown);
        var detail = searchable == 0
            ? "Procurando a base à venda no trade (sem modificadores reconhecidos)…"
            : $"Procurando itens parecidos à venda no trade ({searchable} modificadores)…";
        return new PriceCheckResult(PriceCheckStatus.NotPriced, item.Name, enBase, Detail: detail, Trade: query);
    }

    /// <summary>The rare's tooltip once the trade search answered.</summary>
    public static PriceCheckResult WithTradeEstimate(PriceCheckResult pending, TradeEstimate e, PriceBook book)
    {
        if (e.Typical is not { } typical)
            return pending with
            {
                Status = PriceCheckStatus.NotPriced,
                Detail = e.Total == 0 ? "Nada parecido à venda agora. Pode ser raro de verdade, ou valer pouco." : "Anúncios sem preço reconhecido.",
                Trade = null,
            };
        var similar = pending.Trade?.MapBonuses is { Count: > 0 } ? "drop parecido ou melhor" : e.ModsSearched == 0 ? "mesma base" : $"{e.ModsUsed} de {e.ModsSearched} mods parecidos";
        return pending with
        {
            Status = PriceCheckStatus.Priced,
            UnitDivine = typical,
            PriceLabel = "TÍPICO",
            Detail = $"{e.Total} à venda ({similar}) · mais barato {PriceFormatter.Format(e.Cheapest ?? typical, book.ExaltedPerDivine)}",
            Trade = null,
        };
    }

    private static readonly string[] ArmourProps = ["Armour: ", "Evasion Rating: ", "Energy Shield: ", "Armadura: ", "Evasão: ", "Escudo de Energia: "];
    private static readonly string[] WeaponProps = ["Physical Damage: ", "Attacks per Second: ", "Dano Físico: ", "Ataques por Segundo: "];
    private static readonly Dictionary<string, string> ClassPtToEn = new(StringComparer.OrdinalIgnoreCase)
    {
        ["Armaduras de Corpo"] = "Body Armours", ["Luvas"] = "Gloves", ["Botas"] = "Boots", ["Elmos"] = "Helmets",
        ["Amuletos"] = "Amulets", ["Anéis"] = "Rings", ["Cintos"] = "Belts", ["Escudos"] = "Shields", ["Cetros"] = "Sceptres",
        ["Cajados"] = "Staves", ["Varinhas"] = "Wands", ["Focos"] = "Foci", ["Joias"] = "Jewels", ["Frascos"] = "Flasks",
    };

    private static ItemContext ContextOf(ItemModel item)
    {
        var lines = item.RawText.Replace("\r", "").Split('\n');
        var armour = lines.Any(l => ArmourProps.Any(p => l.StartsWith(p, StringComparison.Ordinal)));
        var weapon = lines.Any(l => WeaponProps.Any(p => l.StartsWith(p, StringComparison.Ordinal)));
        var cls = item.ItemClass is null ? null : ClassPtToEn.GetValueOrDefault(item.ItemClass, item.ItemClass);
        return new ItemContext(armour, weapon, cls);
    }

    private static bool LooksLikeMod(string line) =>
        line.Length > 3 && !line.StartsWith('{') && !line.Contains(": ", StringComparison.Ordinal) && line.Any(char.IsDigit);

    private static PriceCheckResult CheckMagic(ItemModel item, ItemNameIndex index)
    {
        var baseEntry = index.FindContainedBase(item.Name);
        var name = baseEntry is null ? item.Name : $"{item.Name} ({baseEntry.RefName})";
        return new PriceCheckResult(PriceCheckStatus.NotPriced, name, baseEntry?.RefName, Detail: "Item mágico: sem preço de referência no poe.ninja.");
    }

    private static PriceCheckResult CheckStackable(ItemModel item, ItemNameIndex index, PriceBook book)
    {
        foreach (var enName in EnglishCandidates(item, index))
        {
            if (book.TryGetStackable(enName, out var price))
                return Priced(item, price.Name, price.DivineValue, book, $"poe.ninja · {price.Category}");
        }
        var known = EnglishCandidates(item, index).FirstOrDefault();
        return new PriceCheckResult(PriceCheckStatus.NotPriced, item.Name, known,
            Detail: known is null ? "Nome não encontrado na tabela de tradução." : "Sem preço no poe.ninja para este item.");
    }

    /// <summary>English names to try, most specific first ("Uncut Skill Gem (Level 20)" before "Uncut Skill Gem").</summary>
    private static IEnumerable<string> EnglishCandidates(ItemModel item, ItemNameIndex index)
    {
        var seen = new HashSet<string>();
        string? en = null;
        if (index.TryFind(item.Name, ItemNameIndex.NsItem, out var e)) en = e.RefName;

        if (item.GemLevel is { } lvl)
        {
            if (en is not null && seen.Add($"{en} (Level {lvl})")) yield return $"{en} (Level {lvl})";
            if (index.TryFind($"{item.Name} (Nível {lvl})", ItemNameIndex.NsItem, out var g) && seen.Add(g.RefName)) yield return g.RefName;
        }
        if (en is not null && seen.Add(en)) yield return en;
        if (item.Language == "en" && seen.Add(item.Name)) yield return item.Name;
    }

    private static PriceCheckResult Priced(ItemModel item, string enName, double unitDivine, PriceBook book, string detail)
    {
        var unit = PriceFormatter.Format(unitDivine, book.ExaltedPerDivine);
        var stack = item.StackSize > 1 ? PriceFormatter.Format(unitDivine * item.StackSize, book.ExaltedPerDivine) : null;
        return new PriceCheckResult(PriceCheckStatus.Priced, item.Name, enName, unit, stack, item.StackSize, detail, unitDivine);
    }
}
