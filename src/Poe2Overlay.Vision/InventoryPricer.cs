using Poe2Overlay.Pricing;

namespace Poe2Overlay.Vision;

public sealed record CellLabel(int Column, int Row, string RefName, string LocalName, string Text, double TotalDivine, bool Ambiguous, int StackSize);

public sealed record InventoryValuation(IReadOnlyList<CellLabel> Labels, double TotalDivine, string TotalText, int Unrecognized);

public static class InventoryPricer
{
    public static InventoryValuation Price(IReadOnlyList<CellMatch> cells, PriceBook book)
    {
        var labels = new List<CellLabel>();
        foreach (var c in cells)
        {
            if (c.Item is null || !book.TryGetStackable(c.Item.RefName, out var p)) continue;
            var total = p.DivineValue * c.StackSize;
            var text = PriceFormatter.Format(total, book.ExaltedPerDivine) + (c.Item.Ambiguous ? "+" : "");
            labels.Add(new CellLabel(c.Column, c.Row, c.Item.RefName, c.Item.LocalName, text, total, c.Item.Ambiguous, c.StackSize));
        }
        var sum = labels.Sum(l => l.TotalDivine);
        var unrecognized = cells.Count(c => !c.Empty && c.Item is null);
        return new InventoryValuation(labels, sum, PriceFormatter.Format(sum, book.ExaltedPerDivine), unrecognized);
    }
}
