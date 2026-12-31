using Poe2Overlay.Pricing;

namespace Poe2Overlay.Vision;

public sealed record CellLabel(int Column, int Row, string RefName, string LocalName, string Text, double TotalDivine, bool Ambiguous, int StackSize)
{
    /// <summary>Cells covered, for items larger than one (uniques).</summary>
    public int Width { get; init; } = 1;
    public int Height { get; init; } = 1;
}

public sealed record InventoryValuation(IReadOnlyList<CellLabel> Labels, double TotalDivine, string TotalText, int Unrecognized)
{
    /// <summary>Uniques on screen that got no price: not recognized, or nobody is selling one.</summary>
    public int UniquesWithoutPrice { get; init; }
}

public static class InventoryPricer
{
    /// <summary>Money everybody already knows is worth keeping. Greater / Perfect versions are not in this list.</summary>
    private static readonly HashSet<string> CommonCurrency = ["Divine Orb", "Exalted Orb", "Chaos Orb"];

    /// <summary>
    /// The inventory cells to highlight: the most valuable ones, skipping <see cref="CommonCurrency"/> so it does not
    /// hide the items worth noticing. A cell whose tier could not be read may be a Greater / Perfect one, so it stays.
    /// </summary>
    public static IReadOnlyList<CellLabel> TopItems(IEnumerable<CellLabel> labels, int count) =>
        labels.Where(l => l.TotalDivine > 0 && (l.Ambiguous || !CommonCurrency.Contains(l.RefName)))
              .OrderByDescending(l => l.TotalDivine).Take(count).ToList();

    /// <param name="uniques">From <see cref="UniqueFinder"/>; <paramref name="cells"/> must not include the cells they cover.</param>
    public static InventoryValuation Price(IReadOnlyList<CellMatch> cells, PriceBook book, IReadOnlyList<UniqueMatch>? uniques = null)
    {
        var labels = new List<CellLabel>();
        foreach (var c in cells)
        {
            if (c.Item is null) continue;
            var (refName, localName, ambiguous) = c.Resolved;
            if (!book.TryGetStackable(refName, out var p)) continue;
            var total = p.DivineValue * c.StackSize;
            var text = PriceFormatter.Format(total, book.ExaltedPerDivine) + (ambiguous ? "+" : "");
            labels.Add(new CellLabel(c.Column, c.Row, refName, localName, text, total, ambiguous, c.StackSize));
        }
        var pricedUniques = 0;
        foreach (var u in uniques ?? [])
        {
            // when an icon belongs to several uniques, take the cheapest: never overstate
            var prices = (u.Icon?.Names ?? []).Select(n => (n.Name, Ok: book.TryGetUnique(n.Name, n.Base, corrupted: false, out var p), Price: p))
                                              .Where(x => x.Ok).OrderBy(x => x.Price.DivineValue).ToList();
            if (prices.Count == 0) continue;
            pricedUniques++;
            var (name, _, price) = prices[0];
            var ambiguous = prices.Count > 1;
            labels.Add(new CellLabel(u.Column, u.Row, name, name, PriceFormatter.Format(price.DivineValue, book.ExaltedPerDivine) + (ambiguous ? "+" : ""),
                                     price.DivineValue, ambiguous, 1) { Width = u.Width, Height = u.Height });
        }
        var sum = labels.Sum(l => l.TotalDivine);
        var unrecognized = cells.Count(c => !c.Empty) + (uniques?.Count ?? 0) - labels.Count;
        return new InventoryValuation(labels, sum, PriceFormatter.Format(sum, book.ExaltedPerDivine), unrecognized)
        {
            UniquesWithoutPrice = (uniques?.Count ?? 0) - pricedUniques,
        };
    }
}
