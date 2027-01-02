using System.Globalization;
using System.Text.RegularExpressions;
using Poe2Overlay.Domain.Trade;

namespace Poe2Overlay.Domain.Items;

public enum RatingLevel { Low, Medium, High }

/// <summary>What a tablet or waystone does to the map, in plain words.</summary>
/// <param name="Danger">How much harder the map gets because of this item alone.</param>
/// <param name="Loot">How much it raises the general drop (currency included).</param>
/// <param name="Special">How good its mechanic-specific rewards are (Low = nothing special).</param>
/// <param name="Gold">"+34%", or null.</param>
/// <param name="Others">Mods that are neither danger nor profit.</param>
/// <param name="UsesLeft">Uses remaining, when the text says it.</param>
/// <param name="Unknown">Mod lines not recognized, so not counted.</param>
public sealed record MapRating(
    RatingLevel Danger, IReadOnlyList<string> DangerReasons,
    RatingLevel Loot, IReadOnlyList<string> LootReasons,
    RatingLevel Special, IReadOnlyList<string> SpecialReasons,
    string? Gold, IReadOnlyList<string> Others, int? UsesLeft, int Unknown)
{
    /// <summary>Header bonuses, when the item is a waystone.</summary>
    public WaystoneStats? Waystone { get; init; }
}

/// <summary>
/// Rates a tablet from its modifiers. The mod list is the 1.0 pool (poe2db.tw); the weights are a judgement, based on
/// what each mod says and on which ones Maxroll's 1.0 tablet guide calls good or jackpot. They are not drop statistics.
/// </summary>
public static partial class TabletRater
{
    public const int FullUses = 10;

    private sealed record Weight(string Text, int Danger = 0, int Loot = 0, int Special = 0);

    private const string GoldRef = "#% increased Gold found in Map";
    private const string GoldAreaRef = "#% increased Gold found in this Area";

    // key = the stat's English reference text in stats.ndjson; {0} = the mod's value
    private static readonly Dictionary<string, Weight> Weights = new(StringComparer.Ordinal)
    {
        // any tablet
        ["Monsters have #% increased Effectiveness"] = new("monstros {0}% mais fortes", Danger: 1, Loot: 2),
        ["#% increased Rarity of Items found in Map"] = new("raridade dos itens +{0}%", Loot: 2),
        ["#% increased Pack Size in Map"] = new("grupos de monstros +{0}%", Loot: 1),
        ["Map has #% increased Magic Monsters"] = new("monstros mágicos +{0}%", Loot: 1),
        ["Map has #% increased number of Rare Monsters"] = new("monstros raros +{0}%", Danger: 1, Loot: 2),
        ["Map has #% increased Monster Rarity"] = new("raridade dos monstros +{0}%", Danger: 1, Loot: 2),
        [GoldRef] = new("ouro +{0}%"),
        ["#% increased Experience gain in Map"] = new("experiência +{0}%"),
        ["Map contains an additional Rare Chest"] = new("{0} baú(s) raro(s) a mais", Loot: 1),
        ["#% increased Quantity of Waystones found in Map"] = new("Waystones +{0}%", Special: 1),
        ["Map has #% increased chance to contain Shrines"] = new("chance de Shrine +{0}%"),
        ["Map contains an additional Shrine"] = new("{0} Shrine(s) a mais"),
        ["Map has #% increased chance to contain Strongboxes"] = new("chance de Strongbox +{0}%", Loot: 1),
        ["Map contains an additional Strongbox"] = new("{0} Strongbox(es) a mais", Loot: 1),
        ["Map contains # additional Strongboxes"] = new("{0} Strongbox(es) a mais", Loot: 1), // not Overseer
        ["Map has #% increased chance to contain Essences"] = new("chance de Essence +{0}%", Special: 1),
        ["Map contains an additional Essence"] = new("{0} Essence(s) a mais", Special: 1),
        ["Map has #% increased chance to contain Azmeri Spirits"] = new("chance de Azmeri Spirit +{0}%", Loot: 1),
        ["Map contains an additional Azmeri Spirit"] = new("{0} Azmeri Spirit(s) a mais", Danger: 1, Loot: 1),
        ["Map contains # additional Azmeri Spirit"] = new("{0} Azmeri Spirit(s) a mais", Danger: 1, Loot: 1), // not Overseer
        ["Map has #% increased chance to contain Rogue Exiles"] = new("chance de Rogue Exile +{0}%", Loot: 1),
        ["Map is inhabited by # additional Rogue Exile"] = new("{0} Rogue Exile(s) a mais", Danger: 1, Special: 1),
        ["Map contains an additional Summoning Circle"] = new("{0} Summoning Circle(s) a mais", Danger: 1, Loot: 1),
        ["Map has #% increased chance to contain a Summoning Circle"] = new("chance de Summoning Circle +{0}%", Loot: 1),
        ["Map has # additional random Modifier"] = new("{0} mod de mapa aleatório a mais", Danger: 1, Loot: 2),
        ["Unique Monsters have # additional Rare Modifier"] = new("chefes e únicos com {0} mod a mais", Danger: 2, Loot: 1),

        // the same mods in wordings that the game data also files under these names
        ["#% increased Rarity of Items found"] = new("raridade dos itens +{0}%", Loot: 2),
        ["#% increased Experience gain"] = new("experiência +{0}%"),
        [GoldAreaRef] = new("ouro +{0}%"),

        // Ritual
        ["Ritual Altars in Map allow rerolling Favours an additional time"] = new("trocar os Favours {0} vez(es) a mais", Special: 2),
        ["Ritual Favours in Map have #% increased chance to be Omens"] = new("chance de Omen no Ritual +{0}%", Special: 2),
        ["Monsters Sacrificed at Ritual Altars in Map grant #% increased Tribute"] = new("Tribute +{0}%", Special: 1),
        ["Rerolling Favours at Ritual Altars in Map costs #% increased Tribute"] = new("trocar os Favours custa {0}% menos", Special: 1),
        ["Deferring Favours at Ritual Altars in Map costs #% increased Tribute"] = new("adiar Favour custa {0}% menos", Special: 1),
        ["Favours Deferred at Ritual Altars in Map reappear #% sooner"] = new("Favour adiado volta {0}% mais cedo"),
        ["Favours Rerolled at Ritual Altars in Map have #% chance to cost no Tribute"] = new("{0}% de chance de trocar Favours de graça"),
        ["Revived Monsters from Ritual Altars in Map have #% increased chance to be Magic"] = new("mágicos no Ritual +{0}%", Special: 1),
        ["Revived Monsters from Ritual Altars in Map have #% increased chance to be Rare"] = new("raros no Ritual +{0}%", Danger: 1, Special: 1),

        // Abyss
        ["Abysses in Map spawn #% increased Monsters"] = new("monstros dos Abysses +{0}%", Danger: 1, Loot: 1),
        ["# additional Rare Monsters are spawned from Abysses in Map"] = new("{0} raros a mais nos Abysses", Danger: 1, Loot: 2),
        ["Abyssal Monsters have #% increased Effectiveness for each closed Pit, up to 100%"] = new("monstros do Abyss {0}% mais fortes a cada fosso (até 100%)", Danger: 3, Loot: 2, Special: 1),
        ["Abysses in Map have #% increased chance to lead to an Abyssal Depths"] = new("chance de Abyssal Depths +{0}%", Danger: 1, Special: 2),
        ["Map contains an additional Abyss"] = new("{0} Abyss a mais", Special: 1),
        ["Abyss Pits in Map are twice as likely to have Rewards"] = new("fossos com o dobro da chance de recompensa", Special: 1),
        ["Map has #% chance to contain four additional Abysses"] = new("{0}% de chance de 4 Abysses a mais", Danger: 1, Special: 1),
        ["#% increased chance for Abyssal monsters in Map to have Abyssal Modifiers"] = new("mods de Abyss nos monstros +{0}%", Danger: 2, Loot: 1),
        ["#% increased chance for Desecrated Currency from Abysses in Map"] = new("moedas do Abyss +{0}%", Loot: 1, Special: 1),

        // Breach
        ["#% increased Quantity of Hiveblood found in Map"] = new("Hiveblood +{0}%", Special: 1),
        ["#% increased Quantity of Wombgifts found in Map"] = new("Wombgifts +{0}%", Special: 1),
        ["Wombgifts have #% chance to drop one Level higher in Map"] = new("{0}% de chance de Wombgift de nível maior", Special: 1),
        ["Unstable Breaches in Map have #% increased chance to contain Vruun, Marshal of Xesht"] = new("chance do chefe Vruun +{0}%", Danger: 2, Special: 1),
        ["Unstable Breaches in Map spawn an additional Rare Monster when Stabilised"] = new("{0} raro(s) a mais ao estabilizar Breach", Danger: 1, Special: 2),
        ["#% increased Effectiveness of Rare Breach Monsters in Map"] = new("raros da Breach {0}% mais fortes", Danger: 1, Special: 1),
        ["Breaches in Map have #% increased Pack Size"] = new("grupos na Breach +{0}%", Loot: 1),

        // Delirium
        ["#% increased Stack size of Simulacrum Splinters found in Map"] = new("Simulacrum Splinters +{0}%", Special: 1),
        ["Delirium Fog in Map lasts # additional seconds before dissipating"] = new("névoa dura {0} s a mais", Special: 1),
        ["Delirium Fog in Map dissipates #% faster"] = new("névoa some {0}% mais devagar", Special: 1),
        ["Delirium Fog in Map applies #% increased Deliriousness to Players"] = new("monstros {0}% mais delirantes", Danger: 2, Loot: 1),
        ["Delirium Monsters in Map have #% increased Pack Size"] = new("grupos do Delirium +{0}%", Danger: 1, Loot: 1),
        ["Delirium Fog in Map spawns #% increased Fracturing Mirrors"] = new("Fracturing Mirrors +{0}%", Special: 1),
        ["Slaying Rare Monsters in Map pauses the Delirium Mirror Timer for 1 second"] = new("matar raro segura a névoa por {0} s", Special: 1),
        ["Delirium Encounters in Map are #% more likely to spawn Unique Bosses"] = new("chance de chefe do Delirium +{0}%", Danger: 1, Special: 1),
        ["Delirium Fog in Map spawns #% increased Mirror Shards"] = new("espelhos na névoa +{0}%", Special: 1),

        // Expedition
        ["#% increased Expedition Explosive Area of Effect in Map"] = new("explosão da Expedition +{0}%"),
        ["#% increased Quantity of Expedition Logbooks dropped by Runic Monsters in Map"] = new("Logbooks +{0}%", Special: 1),
        ["Map contains #% increased number of Runic Monster Markers"] = new("monstros rúnicos +{0}%", Danger: 1, Special: 1),
        ["Monsters from Verisium Remnants drop #% increased Verisium"] = new("Verisium +{0}%", Special: 1),
        ["The first unearthed Runic Monster will be a Rare Monster in Map"] = new("{0} rúnico(s) sempre raro(s)", Danger: 1, Special: 1),
        ["Expeditions contain 1 Additional Verisium Sentry in Map"] = new("{0} Verisium Sentry a mais", Danger: 1, Special: 1),
        ["#% increased Expedition Monster Rarity in Map"] = new("raridade dos monstros da Expedition +{0}%", Danger: 1, Loot: 1),
        ["Expeditions contain 1 Additional Boss encased in ice in Map"] = new("{0} chefe congelado a mais na Expedition", Danger: 2, Special: 1),
        ["Expeditions contain 1 buried Strongbox in Map"] = new("{0} Strongbox enterrada na Expedition", Loot: 1),
        ["Expeditions contain 1 Vaal Relic in Map"] = new("{0} Vaal Relic na Expedition", Special: 1),
        ["Expeditions have #% Surpassing chance to contain an additional Verisium Remnant"] = new("{0}% de chance de Verisium Remnant a mais", Special: 2),
        ["Expeditions have #% Surpassing chance to Duplicate Runic Monsters in Map"] = new("{0}% de chance de duplicar os rúnicos", Danger: 1, Special: 1),
        ["Verisium Remnants have #% chance to add an additional Runic Modifier in Map"] = new("{0}% de chance de mod rúnico a mais", Danger: 1, Special: 1),

        // Overseer
        ["#% increased Quantity of Waystones dropped by Map Bosses"] = new("Waystones do chefe +{0}%", Special: 1),
        ["Map Bosses grant #% increased Experience"] = new("experiência do chefe +{0}%"),
        ["#% increased Rarity of Items dropped by Map Bosses"] = new("raridade do drop do chefe +{0}%", Loot: 1, Special: 1),
        ["#% increased Quantity of Items dropped by Map Bosses"] = new("drop do chefe +{0}%", Loot: 1, Special: 1),

        // Temple
        ["#% increased Pack Size for Monsters around Vaal Beacons in Map"] = new("grupos nos Vaal Beacons +{0}%", Loot: 1),
        ["# extra pack of Monsters around Vaal Beacons in Map"] = new("{0} grupo a mais nos Vaal Beacons", Loot: 1),
        ["#% chance for an extra packs of Monsters around Vaal Beacons in Map"] = new("{0}% de chance de mais grupos nos Vaal Beacons", Loot: 1),
        ["#% increased chance Vaal Beacons summon additional Monsters in Map"] = new("chance de Vaal Beacon chamar mais monstros +{0}%", Loot: 1),
        ["#% chance to gain an additional Crystal from Vaal Beacons in Map"] = new("{0}% de chance de Crystal a mais", Special: 2),
        ["#% chance to add a Vaal Beacon Unique Monster to the Map"] = new("{0}% de chance de único no Vaal Beacon", Danger: 1, Special: 1),
        ["#% increased chance Vaal Beacon Chests are Rare in Map"] = new("baús raros nos Vaal Beacons +{0}%", Loot: 1),
    };

    public static bool IsTablet(string? englishBase) => englishBase?.EndsWith(" Tablet", StringComparison.Ordinal) == true;

    /// <summary>Some stats differ for the Overseer Tablet; the stat table tests the base name.</summary>
    public static ItemContext ContextOf(string englishBase) => new(false, false, englishBase);

    public static bool Knows(string statRef) => Weights.ContainsKey(statRef);

    // "10 uses remaining" / "Restam 10 utilizações"
    [GeneratedRegex(@"^(?:(?<n>\d+) uses? remaining|Restam? (?<n>\d+) utiliza.*)$", RegexOptions.IgnoreCase)]
    private static partial Regex Uses();

    public static MapRating Rate(ItemModel item, StatIndex stats, string englishBase)
    {
        var context = ContextOf(englishBase);
        List<string> danger = [], loot = [], special = [], others = [];
        int dangerPoints = 0, lootPoints = 0, specialPoints = 0, unknown = 0;
        int? uses = null;
        string? gold = null;
        foreach (var line in item.ModLines)
        {
            if (line.StartsWith('{')) continue; // advanced-copy header
            if (Uses().Match(line) is { Success: true } u) { uses = int.Parse(u.Groups["n"].Value, CultureInfo.InvariantCulture); continue; }
            var mod = stats.Match(line, context);
            if (mod is null || !Weights.TryGetValue(mod.Ref, out var w))
            {
                if (mod is not null || line.Any(char.IsDigit)) unknown++;
                continue;
            }
            var value = Math.Abs(mod.Value ?? 1).ToString("0.#", CultureInfo.GetCultureInfo("pt-BR"));
            if (mod.Ref is GoldRef or GoldAreaRef) { gold = $"+{value}%"; continue; }
            var text = string.Format(CultureInfo.InvariantCulture, w.Text, value);
            dangerPoints += w.Danger;
            lootPoints += w.Loot;
            specialPoints += w.Special;
            if (w.Danger > 0) danger.Add(text);
            if (w.Loot > 0) loot.Add(text);
            if (w.Special > 0) special.Add(text);
            if (w is { Danger: 0, Loot: 0, Special: 0 }) others.Add(text);
        }
        return new MapRating(
            Level(dangerPoints, 2, 3), danger,
            Level(lootPoints, 2, 4), loot, // 4 = two of the strong mods together
            Level(specialPoints, 1, 2), special,
            gold, others, uses, unknown);
    }

    private static RatingLevel Level(int points, int medium, int high) =>
        points >= high ? RatingLevel.High : points >= medium ? RatingLevel.Medium : RatingLevel.Low;
}
