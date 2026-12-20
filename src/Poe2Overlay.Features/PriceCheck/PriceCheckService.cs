using Poe2Overlay.Domain.Items;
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
    ItemRarity Rarity = ItemRarity.Unknown);

/// <summary>Clipboard text → parsed item → English name → poe.ninja price.</summary>
public sealed class PriceCheckService
{
    private readonly ItemTextParser _parser;
    private readonly IReadOnlyDictionary<string, ItemNameIndex> _indexes;
    private readonly Func<PriceBook?> _book;

    public PriceCheckService(ItemTextParser parser, IEnumerable<ItemNameIndex> indexes, Func<PriceBook?> currentBook)
    {
        _parser = parser;
        _indexes = indexes.ToDictionary(i => i.Language);
        _book = currentBook;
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
            ItemRarity.Rare => new PriceCheckResult(PriceCheckStatus.NotPriced, item.Name, item.BaseType, Detail: "Item raro: cada um é diferente, então o preço vem de itens parecidos à venda no trade. Isso chega na próxima versão."),
            ItemRarity.Magic => CheckMagic(item, index),
            _ => CheckStackable(item, index, book),
        };
        return result with { Rarity = item.Rarity };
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
