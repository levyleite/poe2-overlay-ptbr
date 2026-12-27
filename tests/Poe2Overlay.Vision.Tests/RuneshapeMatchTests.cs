using Poe2Overlay.Vision;
using Xunit;

namespace Poe2Overlay.Vision.Tests;

public class RuneshapeMatchTests
{
    private static readonly string[] Names =
    [
        "Hedgewitch Assandra's Rune of Wisdom", "Thane Girt's Rune of Wildness", "Thane Grannell's Rune of Mastery",
        "Thane Leld's Rune of Spring", "Thane Myrk's Rune of Summer", "Iron Rune",
    ];

    [Theory]
    [InlineData("Hedgewitch Assandra's Rune of Wisdom", "Hedgewitch Assandra's Rune of Wisdom")]
    [InlineData("Thane Cirt's Rune of Wildness", "Thane Girt's Rune of Wildness")] // OCR typo
    [InlineData("Thane Grannell’s Rune of Mastery", "Thane Grannell's Rune of Mastery")]
    public void Matches_known_names_despite_ocr_noise(string ocr, string expected)
    {
        var (name, sim) = RuneshapeReader.BestMatch(ocr, Names);
        Assert.Equal(expected, name);
        Assert.True(sim >= RuneshapeReader.MinSimilarity, $"similaridade {sim}");
    }

    [Theory]
    [InlineData("Support: Runic Extraction", "Runic Extraction")]
    [InlineData("Skill; Rain of B1ades", "Rain of Blades")] // OCR noise
    [InlineData("gou Support: Fist of Kalguur", "Fist Of Kalguur")]
    public void Reads_gem_rewards_without_a_quantity(string ocr, string expected)
    {
        var line = RuneshapeReader.Special(ocr, 0, 10, new Poe2Overlay.Pricing.PriceBook("x"), ["Rain of Blades", "Runic Extraction", "Runic Infusion", "Fist Of Kalguur"]);
        Assert.True(line is { IsGem: true, TotalDivine: null });
        Assert.Equal(expected, line!.Name);
    }

    [Fact]
    public void Verisium_pile_has_a_unit_price_but_no_total()
    {
        var book = new Poe2Overlay.Pricing.PriceBook("x");
        book.AddExchangeOverview("Verisium", "{\"core\":{\"primary\":\"divine\",\"rates\":{\"exalted\":300}},\"items\":[{\"id\":\"verisium\",\"name\":\"Verisium\"}],\"lines\":[{\"id\":\"verisium\",\"primaryValue\":0.01}]}");
        var line = RuneshapeReader.Special("Verisium Pile", 0, 10, book, []);
        Assert.True(line is { UnknownQuantity: true, UnitDivine: 0.01, TotalDivine: null });
        Assert.Null(RuneshapeReader.Special("1x Saqawal's Rune of the Sky", 0, 10, book, []));
    }

    [Fact]
    public void Truncated_name_is_not_trusted_as_a_full_match()
    {
        // what the old, too narrow capture saw: the start of the line was cut off
        var (_, sim) = RuneshapeReader.BestMatch("witch Assandra's Rune of Wisdom", Names);
        Assert.True(sim < 0.9);
    }
}
