using System.Text.Json;
using System.Text.RegularExpressions;
using Poe2Overlay.Domain.Items;
using Poe2Overlay.Domain.Localization;
using Poe2Overlay.Domain.Trade;

namespace Poe2Overlay.Domain.Tests;

public class TabletTests
{
    private static readonly string DataDir = Path.Combine(AppContext.BaseDirectory, "data", "ee2");
    private static readonly Lazy<ItemTextParser> Parser = new(() => new ItemTextParser(
        new[] { "pt", "en" }.Select(l => ClientStrings.Load(l, Path.Combine(DataDir, l, "client_strings.js")))));
    private static readonly Dictionary<string, StatIndex> Stats =
        new[] { "pt", "en" }.ToDictionary(l => l, l => StatIndex.Load(l, Path.Combine(DataDir, l, "stats.ndjson")));

    private static TabletRating Rate(string text, string englishBase = "Ritual Tablet")
    {
        Assert.True(Parser.Value.TryParse(text, out var item, out var error), error);
        return TabletRater.Rate(item, Stats[item.Language], englishBase);
    }

    private static TabletRating RateMods(params string[] mods) =>
        Rate("Item Class: Tablet\nRarity: Rare\nCyclopean Challenge\nRitual Tablet\n--------\nItem Level: 79\n--------\nAdds Ritual Altars to a Map\n10 uses remaining\n--------\n"
             + string.Join('\n', mods) + "\n--------\nCan be used in a personal Map Device to add modifiers to a Map.\n");

    [Fact]
    public void Rates_a_real_captured_tablet()
    {
        var r = Rate(File.ReadAllText(Path.Combine(AppContext.BaseDirectory, "Fixtures", "en-tablet.txt")), "Irradiated Tablet");
        Assert.Equal(TabletLevel.Medium, r.Danger); // unique monsters with one more modifier
        Assert.Equal(TabletLevel.Medium, r.Loot);
        Assert.Equal(TabletLevel.Low, r.Special);
        Assert.Equal("+34%", r.Gold);
        Assert.Equal(7, r.UsesLeft);
        Assert.Equal(0, r.Unknown);
        Assert.Equal(["chance de Shrine +93%"], r.Others);
    }

    [Fact]
    public void Ritual_tablet_with_weak_mods_is_safe_and_nothing_special()
    {
        var r = RateMods("Monsters have 10% increased Effectiveness", "Map has 30% increased Magic Monsters", "Map has 74% increased chance to contain Shrines");
        Assert.Equal((TabletLevel.Low, TabletLevel.Medium, TabletLevel.Low), (r.Danger, r.Loot, r.Special));
        Assert.Equal(["monstros 10% mais fortes"], r.DangerReasons);
        Assert.Equal(10, r.UsesLeft);
        Assert.Equal(0, r.Unknown);
    }

    [Fact]
    public void Two_strong_mods_are_high_loot_and_omens_are_great()
    {
        var r = RateMods("Monsters have 15% increased Effectiveness", "Map has 35% increased number of Rare Monsters", "Ritual Favours in Map have 70% increased chance to be Omens");
        Assert.Equal((TabletLevel.Medium, TabletLevel.High, TabletLevel.High), (r.Danger, r.Loot, r.Special));
    }

    [Fact]
    public void Reduced_cost_is_shown_as_a_positive_number()
    {
        Assert.Equal(["trocar os Favours custa 25% menos"], RateMods("Rerolling Favours at Ritual Altars in Map costs 25% reduced Tribute").SpecialReasons);
    }

    [Fact]
    public void Unknown_mod_is_reported_not_ignored() => Assert.Equal(1, RateMods("Monsters have 12% increased Silliness").Unknown);

    [Fact]
    public void Overseer_tablet_has_its_own_trade_id_for_strongboxes()
    {
        string? Id(string tablet) => Stats["en"].Match("Map contains an additional Strongbox", TabletRater.ContextOf(tablet))?.TradeId;
        Assert.Equal("explicit.stat_3040603554", Id("Overseer Tablet"));
        Assert.Equal("explicit.stat_3240183538", Id("Ritual Tablet"));
    }

    /// <summary>Every modifier of the 1.0 pool, in every wording the game data has for it, in both languages.</summary>
    [Theory]
    [InlineData("en")]
    [InlineData("pt")]
    public void Every_tablet_mod_is_recognized_and_rated(string language)
    {
        var pool = File.ReadAllLines(Path.Combine(AppContext.BaseDirectory, "Fixtures", "tablet-mods.txt")).Where(l => l.Length > 0 && !l.StartsWith("//")).ToHashSet();
        Assert.True(pool.Count > 70);
        var seen = new HashSet<string>();
        var bad = new List<string>();
        foreach (var line in File.ReadLines(Path.Combine(DataDir, language, "stats.ndjson")).Where(l => l.Length > 0))
        {
            using var doc = JsonDocument.Parse(line);
            var root = doc.RootElement;
            foreach (var stat in root.TryGetProperty("stats", out var group) ? group.EnumerateArray().ToList() : [root])
            {
                var reference = stat.GetProperty("ref").GetString()!;
                if (!pool.Contains(reference)) continue;
                var any = false;
                foreach (var m in stat.GetProperty("matchers").EnumerateArray())
                {
                    var text = Regex.Replace(m.GetProperty("string").GetString()!, "#", "20");
                    if (text.Contains('\n')) continue;
                    foreach (var tablet in new[] { "Ritual Tablet", "Overseer Tablet" })
                    {
                        var match = Stats[language].Match(text, TabletRater.ContextOf(tablet));
                        if (match is not null && TabletRater.Knows(match.Ref)) any = true;
                        else bad.Add($"{reference}: \"{text}\" → {match?.Ref ?? "-"}");
                    }
                }
                if (any) seen.Add(reference);
            }
        }
        Assert.Empty(pool.Except(seen));
        Assert.True(bad.Count == 0, string.Join("\n", bad));
    }
}
