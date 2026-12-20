using Poe2Overlay.Domain.Trade;
using Poe2Overlay.Pricing;
using Xunit;

namespace Poe2Overlay.Pricing.Tests;

public class TradeQueryTests
{
    private static ModStat Mod(string id, double value, int better = 1) => new("x", "x", id, ModKind.Explicit, value, better);

    [Fact]
    public void Asks_for_similar_values_and_lets_one_mod_differ()
    {
        var mods = new[] { Mod("explicit.a", 100), Mod("explicit.b", 40), Mod("explicit.c", 5), Mod("explicit.d", -20, -1) };
        var q = TradeClient.BuildQuery("Arcane Raiment", mods, need: 3).ToJsonString();

        Assert.Contains("\"type\":\"Arcane Raiment\"", q);
        Assert.Contains("\"type\":\"count\",\"value\":{\"min\":3}", q);
        Assert.Contains("{\"id\":\"explicit.a\",\"value\":{\"min\":85}}", q);   // 85% of 100
        Assert.Contains("{\"id\":\"explicit.c\",\"value\":{\"min\":4.2}}", q);  // small values keep a decimal, rounded down
        Assert.Contains("{\"id\":\"explicit.d\",\"value\":{\"max\":-23}}", q);  // lower is better → a max
        Assert.Contains("\"sort\":{\"price\":\"asc\"}", q);
    }

    [Fact]
    public void Typical_price_ignores_a_troll_listing()
    {
        var e = new TradeEstimate(4, [0.03, 0.045, 0.09, 0.9], 5, 6, "u");
        Assert.Equal(0.045, e.Typical);
        Assert.Equal(0.03, e.Cheapest);
    }
}
