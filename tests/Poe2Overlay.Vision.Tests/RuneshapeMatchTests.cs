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

    [Fact]
    public void Truncated_name_is_not_trusted_as_a_full_match()
    {
        // what the old, too narrow capture saw: the start of the line was cut off
        var (_, sim) = RuneshapeReader.BestMatch("witch Assandra's Rune of Wisdom", Names);
        Assert.True(sim < 0.9);
    }
}
