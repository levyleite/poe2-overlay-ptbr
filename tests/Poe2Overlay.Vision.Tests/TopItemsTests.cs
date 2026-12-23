namespace Poe2Overlay.Vision.Tests;

public class TopItemsTests
{
    private static CellLabel Label(int col, string name, double divine, bool ambiguous = false) =>
        new(col, 0, name, name, "", divine, ambiguous, 1);

    [Fact]
    public void Highlight_skips_plain_divine_exalted_and_chaos()
    {
        CellLabel[] labels =
        [
            Label(0, "Divine Orb", 5), Label(1, "Exalted Orb", 2), Label(2, "Chaos Orb", 3),
            Label(3, "Perfect Exalted Orb", 1), Label(4, "Greater Chaos Orb", 0.5), Label(5, "Regal Orb", 0.1), Label(6, "Verisium", 0.01),
        ];
        Assert.Equal(["Perfect Exalted Orb", "Greater Chaos Orb", "Regal Orb"], InventoryPricer.TopItems(labels, 3).Select(l => l.RefName));
    }

    [Fact]
    public void Only_common_currency_means_no_highlight() =>
        Assert.Empty(InventoryPricer.TopItems([Label(0, "Divine Orb", 1)], 3));

    [Fact]
    public void Unread_tier_can_still_be_highlighted() =>
        Assert.Single(InventoryPricer.TopItems([Label(0, "Chaos Orb", 0.1, ambiguous: true)], 3));
}
