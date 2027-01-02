namespace Poe2Overlay.Domain.Items;

public sealed record MapSearchFilter(string Name, string Explanation, string Text);

/// <summary>
/// Texts for the game's own stash search box (a regex; space = and, | = or, ! = not; 250 characters). The player pastes
/// one and the game highlights every matching waystone and tablet at once: the app reads nothing and sends nothing.
/// English client only. The rules follow <see cref="WaystoneRater"/> and <see cref="TabletRater"/>.
/// </summary>
public static class MapSearchFilters
{
    public const int MaxLength = 250;

    // waystones: the header lines ("Item Rarity: +42%") at or above the WaystoneRater limits
    private const string GoodWaystone = @"m rarity: .?([4-9]|1\d)\d%|r rarity: .?([6-9]|1\d)\d%|(ness|k size): .?([3-9]|1\d)\d%";

    // tablets: the jackpot mods (reroll Favours, Omens, Abyssal Depths, stabilised Breaches, Verisium Remnant, Vaal Crystal, map modifier)
    private const string GoodTablet = "allow re|be omens|al depths|stabilis|onal verisium r|onal crystal|onal random";

    // maximum resistances, map overrun by the Abyssal, Marked for Death, slower per skill used / stronger per closed pit
    private const string DeadlyMods = "m player res|overrun|marked for|for each";

    public static readonly IReadOnlyList<MapSearchFilter> All =
    [
        new("BONS E SEM MOD MORTAL", "Acende waystones de drop alto e tablets com mod raro, sem os mods mais perigosos.", $"\"{GoodWaystone}|{GoodTablet}\" \"!{DeadlyMods}\""),
        new("BONS, MESMO PERIGOSOS", "Acende todos os de drop alto ou com mod raro.", $"\"{GoodWaystone}|{GoodTablet}\""),
        new("PERIGOSOS", "Acende os que têm mod mortal: confira antes de usar.", $"\"{DeadlyMods}\""),
    ];
}
