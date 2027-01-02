using System.Text.RegularExpressions;
using Poe2Overlay.Domain.Items;
using Poe2Overlay.Domain.Localization;
using Poe2Overlay.Domain.Trade;

namespace Poe2Overlay.Domain.Tests;

public class WaystoneTests
{
    private static readonly string DataDir = Path.Combine(AppContext.BaseDirectory, "data", "ee2");
    private static readonly ItemTextParser Parser = new(new[] { "pt", "en" }.Select(l => ClientStrings.Load(l, Path.Combine(DataDir, l, "client_strings.js"))));
    private static readonly StatIndex En = StatIndex.Load("en", Path.Combine(DataDir, "en", "stats.ndjson"));

    private static string Fixture(string name) => File.ReadAllText(Path.Combine(AppContext.BaseDirectory, "Fixtures", name));

    private static string Text(string header, params string[] mods) =>
        "Item Class: Waystones\nRarity: Rare\nForgotten Navigation\nWaystone (Tier 15)\n--------\nMonster Level: 79\nRevives Available: 0\n" + header
        + "\n--------\nItem Level: 79\n--------\n" + string.Join('\n', mods)
        + "\n--------\nCan be used in a Map Device, allowing you to enter a Map. Waystones can only be used once.\n";

    private static MapRating Rate(string text)
    {
        Assert.True(Parser.TryParse(text, out var item, out var error), error);
        return WaystoneRater.Rate(item, En)!;
    }

    [Fact]
    public void Rates_a_real_captured_waystone()
    {
        var r = Rate(Fixture("en-waystone.txt"));
        Assert.Equal(RatingLevel.Low, r.Danger);
        Assert.Equal(2, r.DangerReasons.Count); // poison, and the curse in spite of its "— Unscalable Value"
        Assert.Equal(RatingLevel.Low, r.Loot);
        Assert.Equal(new WaystoneStats(0, 15, 0, 0, 30, 4), r.Waystone);
        Assert.Equal(0, r.Unknown);
    }

    [Fact]
    public void Header_sets_the_loot_and_one_deadly_mod_sets_the_danger()
    {
        var r = Rate(Text("Item Rarity: +42%\nPack Size: +25%\nWaystone Drop Chance: +110%", "-8% maximum Player Resistances", "Monsters are Armoured"));
        Assert.Equal((RatingLevel.High, RatingLevel.High), (r.Danger, r.Loot));
        Assert.Equal(["sua resistência máxima -8%"], r.DangerReasons);
        Assert.Equal(110, r.Waystone!.DropChance);
        Assert.Equal(0, r.Waystone.Revives);
    }

    [Fact]
    public void Two_line_mod_is_recognized()
    {
        var r = Rate(Text("", "Players are Marked for Death for 10 seconds", "after killing a Rare or Unique monster"));
        Assert.Equal(RatingLevel.High, r.Danger);
        Assert.Equal(0, r.Unknown);
    }

    [Fact]
    public void Unidentified_waystone_is_not_rated()
    {
        Assert.True(Parser.TryParse(Text("", "Unidentified"), out var item, out _));
        Assert.Null(WaystoneRater.Rate(item, En));
    }

    private static List<string> Pool(string file) =>
        Fixture(file).Replace("\r", "").Split('\n').Where(l => l.Length > 0 && !l.StartsWith("//")).Select(l => l.Replace("\\n", "\n")).ToList();

    [Fact]
    public void Every_waystone_mod_is_recognized_and_rated()
    {
        var pool = Pool("waystone-mods.txt");
        Assert.True(pool.Count > 45);
        var bad = pool.Where(l => En.Match(l) is not { } m || !WaystoneRater.Knows(m.Ref)).ToList();
        Assert.True(bad.Count == 0, string.Join("\n", bad));
    }

    // the game's search: every quoted term must match; "!" excludes; upper/lower case is ignored
    private static bool Highlights(MapSearchFilter f, string item) => Regex.Matches(f.Text, "\"([^\"]*)\"").Select(m => m.Groups[1].Value)
        .All(t => t[0] == '!' ? !Regex.IsMatch(item, t[1..], RegexOptions.IgnoreCase) : Regex.IsMatch(item, t, RegexOptions.IgnoreCase));

    private static readonly MapSearchFilter GoodSafe = MapSearchFilters.All[0], Good = MapSearchFilters.All[1], Dangerous = MapSearchFilters.All[2];

    [Fact]
    public void Filters_fit_the_search_box() => Assert.All(MapSearchFilters.All, f => Assert.InRange(f.Text.Length, 1, MapSearchFilters.MaxLength));

    [Theory]
    [InlineData("Item Rarity", 40)]
    [InlineData("Monster Rarity", 60)]
    [InlineData("Monster Effectiveness", 30)]
    [InlineData("Pack Size", 30)]
    public void Good_filter_agrees_with_the_rating_at_every_value(string bonus, int limit)
    {
        for (var v = 1; v < 200; v++)
        {
            var text = Text($"{bonus}: +{v}%\nWaystone Drop Chance: +95%", "Monsters are Armoured");
            Assert.Equal(v >= limit, Highlights(Good, text));
            Assert.Equal(v >= limit, Highlights(GoodSafe, text));
            Assert.Equal(v >= limit, Rate(text).Loot == RatingLevel.High);
        }
    }

    [Fact]
    public void Dangerous_filter_finds_exactly_the_deadly_waystone_mods()
    {
        foreach (var mod in Pool("waystone-mods.txt"))
        {
            var text = Text("Item Rarity: +45%", mod);
            var deadly = Rate(text).Danger == RatingLevel.High;
            Assert.True(deadly == Highlights(Dangerous, text), mod);
            Assert.True(deadly != Highlights(GoodSafe, text), mod);
            Assert.True(Highlights(Good, text), mod);
        }
    }

    [Fact]
    public void Filters_agree_with_the_rating_of_every_tablet_mod()
    {
        string[] jackpots = ["rerolling Favours an additional", "to be Omens", "Abyssal Depths", "when Stabilised", "additional Verisium Remnant", "additional Crystal", "additional random Modifier"];
        foreach (var mod in Pool("tablet-mods.txt").Select(l => l.Replace("#", "20")))
        {
            var text = $"Item Class: Tablet\nRarity: Rare\nMythic Precept\nRitual Tablet\n--------\nItem Level: 79\n--------\nAdds Ritual Altars to a Map\n10 uses remaining\n--------\n{mod}\n";
            Assert.True(Parser.TryParse(text, out var item, out _));
            var high = TabletRater.Rate(item, En, "Ritual Tablet").Danger == RatingLevel.High;
            Assert.True(high == Highlights(Dangerous, text), mod);
            Assert.True(jackpots.Any(j => mod.Contains(j)) == Highlights(Good, text), mod);
        }
    }
}
