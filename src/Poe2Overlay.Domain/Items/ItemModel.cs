namespace Poe2Overlay.Domain.Items;

public enum ItemRarity { Unknown, Normal, Magic, Rare, Unique, Gem, Currency, DivinationCard, Quest }

/// <summary>An item as read from the clipboard text (Ctrl+C / Ctrl+Alt+C), in the client's language.</summary>
public sealed record ItemModel
{
    public required string Language { get; init; }
    public string? ItemClass { get; init; }
    public ItemRarity Rarity { get; init; }

    /// <summary>First name line (unique name, rare name, or the only name for currency/normal items).</summary>
    public required string Name { get; init; }

    /// <summary>Second name line for rares/uniques (the base type), otherwise null.</summary>
    public string? BaseType { get; init; }

    public int? ItemLevel { get; init; }
    public int? GemLevel { get; init; }
    public int? Quality { get; init; }
    public int StackSize { get; init; } = 1;
    public int? MaxStackSize { get; init; }
    public bool Corrupted { get; init; }

    /// <summary>Modifier lines (everything after the header sections), raw.</summary>
    public IReadOnlyList<string> ModLines { get; init; } = [];

    public required string RawText { get; init; }
}
