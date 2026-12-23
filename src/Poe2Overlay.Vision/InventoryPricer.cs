using Poe2Overlay.Pricing;

namespace Poe2Overlay.Vision;

public sealed record CellLabel(int Column, int Row, string RefName, string LocalName, string Text, double TotalDivine, bool Ambiguous, int StackSize);

public sealed record InventoryValuation(IReadOnlyList<CellLabel> Labels, double TotalDivine, string TotalText, int Unrecognized);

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

    public static InventoryValuation Price(IReadOnlyList<CellMatch> cells, PriceBook book)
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
        var sum = labels.Sum(l => l.TotalDivine);
        var unrecognized = cells.Count(c => !c.Empty && c.Item is null);
        return new InventoryValuation(labels, sum, PriceFormatter.Format(sum, book.ExaltedPerDivine), unrecognized);
    }
}
