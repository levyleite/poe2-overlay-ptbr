using Poe2Overlay.Domain.Trade;
using Xunit;

namespace Poe2Overlay.Domain.Tests;

public class StatIndexTests
{
    private static readonly string DataDir = Path.Combine(AppContext.BaseDirectory, "data", "ee2");
    private static readonly Lazy<StatIndex> En = new(() => StatIndex.Load("en", Path.Combine(DataDir, "en", "stats.ndjson")));
    private static readonly Lazy<StatIndex> Pt = new(() => StatIndex.Load("pt", Path.Combine(DataDir, "pt", "stats.ndjson")));

    [Theory]
    [InlineData("+30 to Intelligence", 30)]
    [InlineData("+85 to maximum Energy Shield", 85)]
    [InlineData("45% increased Energy Shield", 45)]
    [InlineData("+20% to Lightning Resistance", 20)]
    [InlineData("Adds 10 to 20 Physical Damage", 15)]
    public void Recognizes_english_explicit_mods(string line, double value)
    {
        var m = En.Value.Match(line);
        Assert.NotNull(m);
        Assert.StartsWith("explicit.", m!.TradeId);
        Assert.Equal(value, m.Value);
    }

    [Theory]
    [InlineData("Escudo de energia aumentado em 45%", 45)]
    [InlineData("Dano com arcos aumentado em 13(6-16)%", 13)] // advanced copy range is ignored
    public void Recognizes_portuguese_mods_with_the_same_ids(string line, double value)
    {
        var m = Pt.Value.Match(line);
        Assert.NotNull(m);
        Assert.Equal(value, m!.Value);
    }

    [Fact]
    public void Local_armour_stat_on_armour_and_global_elsewhere()
    {
        var onArmour = En.Value.Match("+85 to maximum Energy Shield", new ItemContext(true, false, "Body Armours"))!;
        var onAmulet = En.Value.Match("+85 to maximum Energy Shield", new ItemContext(false, false, "Amulets"))!;
        Assert.NotEqual(onArmour.TradeId, onAmulet.TradeId);
    }

    [Fact]
    public void Same_stat_in_both_languages_has_the_same_trade_id()
    {
        Assert.Equal(En.Value.Match("45% increased Energy Shield")!.TradeId, Pt.Value.Match("Escudo de energia aumentado em 45%")!.TradeId);
    }

    [Fact]
    public void A_number_fixed_in_the_text_is_not_a_value()
    {
        var m = En.Value.Match("Abyssal Monsters have 12% increased Effectiveness for each closed Pit, up to 100%");
        Assert.Equal(12, m?.Value);
        Assert.Equal(40, Pt.Value.Match("Mapa tem 40% de chance de conter 4 Abismos adicionais")?.Value);
    }

    [Fact]
    public void Marks_implicit_and_ignores_properties()
    {
        Assert.Equal(ModKind.Implicit, En.Value.Match("+30 to Intelligence (implicit)")?.Kind);
        Assert.Null(En.Value.Match("Energy Shield: 250 (augmented)"));
        Assert.Null(En.Value.Match("Item Level: 79"));
    }
}
