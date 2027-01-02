using System.Globalization;
using System.Text.RegularExpressions;
using Poe2Overlay.Domain.Trade;

namespace Poe2Overlay.Domain.Items;

/// <summary>The drop bonuses a waystone shows in its header, in percent.</summary>
public sealed record WaystoneStats(int ItemRarity, int PackSize, int MonsterRarity, int Effectiveness, int DropChance, int? Revives);

/// <summary>
/// Rates a waystone. The reward is read from the header (the game already adds it up); the mods are only the danger.
/// Mod list: the 1.0 pool (poe2db.tw). The danger weights are a judgement from what each mod says.
/// </summary>
public static partial class WaystoneRater
{
    // "high drop" = any one of these; roughly the best third of the tier 15 rares for sale when this was written
    public const int GoodItemRarity = 40, GoodMonsterRarity = 60, GoodEffectiveness = 30, GoodPackSize = 30;
    private const int Deadly = 3; // one of these is enough to call the map dangerous

    private sealed record Weight(string Text, int Danger = 0, int Special = 0);

    private static readonly Dictionary<string, Weight> Weights = new(StringComparer.Ordinal)
    {
        ["Monsters deal #% of Damage as Extra Fire"] = new("+{0}% de dano de fogo", 1),
        ["Monsters deal #% of Damage as Extra Cold"] = new("+{0}% de dano de frio", 1),
        ["Monsters deal #% of Damage as Extra Lightning"] = new("+{0}% de dano elétrico", 1),
        ["Monsters deal #% of Damage as Extra Chaos"] = new("+{0}% de dano de caos", 2),
        ["#% increased Monster Damage"] = new("dano dos monstros +{0}%", 2),
        ["Monsters have #% increased Attack, Cast and Movement Speed"] = new("monstros {0}% mais rápidos", 2),
        ["Monsters have #% increased Critical Hit Chance"] = new("crítico dos monstros +{0}%", 2),
        ["Monsters have #% Critical Damage Bonus"] = new("dano crítico +{0}%"),
        ["#% more Monster Life"] = new("vida dos monstros +{0}%"),
        ["#% Monster Elemental Resistances"] = new("resistência dos monstros +{0}%"),
        ["Monsters are Armoured"] = new("monstros com armadura"),
        ["Monsters are Evasive"] = new("monstros com evasão"),
        ["Monsters gain #% of maximum Life as Extra maximum Energy Shield"] = new("monstros com escudo +{0}%"),
        ["Monsters have #% chance to Poison on Hit"] = new("{0}% de chance de envenenar", 1),
        ["Monsters have #% chance to inflict Bleeding on Hit"] = new("{0}% de chance de sangrar", 1),
        ["Monsters have #% increased Ailment Threshold"] = new("monstros resistem mais a ailments"),
        ["Monsters have #% increased Stun Threshold"] = new("monstros resistem mais a stun"),
        ["Monsters Break Armour equal to #% of Physical Damage dealt"] = new("quebram a sua armadura", 1),
        ["Monsters have #% increased Accuracy Rating"] = new("precisão dos monstros +{0}%"),
        ["Monsters have #% increased Stun Buildup"] = new("stun em você +{0}%", 1),
        ["Monster have #% increased Elemental Ailment Application"] = new("ailments em você +{0}%", 1),
        ["Players are periodically Cursed with Enfeeble"] = new("maldição Enfeeble (você dá menos dano)", 1),
        ["Players are periodically Cursed with Temporal Chains"] = new("maldição Temporal Chains (você fica lento)", 1),
        ["Players are periodically Cursed with Elemental Weakness"] = new("maldição Elemental Weakness (menos resistência)", 2),
        ["Area has patches of Ignited Ground"] = new("chão em chamas", 1),
        ["Area has patches of Chilled Ground"] = new("chão congelante", 1),
        ["Area has patches of Shocked Ground"] = new("chão eletrificado", 1),
        ["Monster Damage Penetrates #% Elemental Resistances"] = new("ignoram {0}% da sua resistência", 2),
        ["#% maximum Player Resistances"] = new("sua resistência máxima -{0}%", Deadly),
        ["Players gain #% reduced Flask Charges"] = new("{0}% menos cargas de frasco", 1),
        ["Players have #% less Recovery Rate of Life and Energy Shield"] = new("você recupera vida {0}% mais devagar", 2),
        ["Players have #% more Cooldown Recovery Rate"] = new("cooldowns {0}% mais lentos", 1),
        ["Monsters take #% reduced Extra Damage from Critical Hits"] = new("seu crítico bate {0}% menos"),
        ["#% less effect of Curses on Monsters"] = new("suas maldições {0}% mais fracas"),

        // desecrated
        ["# additional Rare Monsters are spawned from Abysses in Map"] = new("{0} raros a mais nos Abysses", 1, 1),
        ["Map is overrun by the Abyssal"] = new("mapa tomado pelo Abyss", Deadly, 2),
        ["Map contains # additional Abysses"] = new("{0} Abysses a mais", 1, 1),
        ["Map contains an additional Abyss"] = new("{0} Abysses a mais", 1, 1),
        ["Abysses in Map spawn #% increased Monsters"] = new("monstros dos Abysses +{0}%", 1, 1),
        ["Abyssal Monsters grant #% increased Experience"] = new("experiência do Abyss +{0}%"),
        ["Abysses lead to an Abyssal Depths"] = new("Abyssal Depths garantido", 1, 2),
        ["Abysses lead to an Abyssal Boss"] = new("chefe do Abyss garantido", 2, 2),
        ["Abyss Pits have #% chance to spawn all Monsters as at least Magic"] = new("{0}% dos fossos só com mágicos ou melhor", 1, 1),
        ["Abyss Cracks have #% chance to spawn all Monsters as at least Magic"] = new("{0}% das fendas só com mágicos ou melhor", 0, 1),
        ["Abyssal Monsters in Map have increased Difficulty and Reward for each closed Pit"] = new("Abyss mais difícil e melhor a cada fosso", Deadly, 2),
        ["Area contains an additional Incubator Queen"] = new("{0} Incubator Queen a mais", 2, 1),
        ["Area has patches of Mana Siphoning Ground"] = new("chão que drena mana", 2),
        ["Natural Rare Monsters in Area have # extra Abyssal Modifier"] = new("raros com {0} mod de Abyss a mais", 2, 1),
        ["Natural Rare Monsters in Area Eat the Souls of slain Monsters in their Presence"] = new("raros ficam mais fortes com mortes por perto", 2),
        ["Players steal the Eaten Souls of Slain Rare Monsters in Area"] = new("você rouba as almas dos raros"),
        ["Abyss Pits in Map are twice as likely to have Rewards"] = new("fossos sempre com recompensa", 0, 2),
        ["Monsters inflict # Grasping Vine on Hit"] = new("vinhas que prendem você", 2),
        ["Players have #% more Movement and Skill Speed for each time they've used a Skill Recently"] = new("você fica mais lento a cada skill", Deadly),
        ["Players and their Minions deal no damage for 3 out of every 10 seconds"] = new("3 s sem dar dano a cada 10 s", 2),
        ["Players are Marked for Death for # seconds\nafter killing a Rare or Unique monster"] = new("Marked for Death ao matar raro ou único", Deadly),
    };

    public static bool IsWaystone(string? englishBase) => englishBase?.StartsWith("Waystone (Tier", StringComparison.Ordinal) == true;

    public static bool Knows(string statRef) => Weights.ContainsKey(statRef);

    // header labels in English / Portuguese (client_strings.js of EE2)
    private static readonly string[] RarityLabels = ["Item Rarity: ", "Raridade de Itens: "];
    private static readonly string[] PackLabels = ["Pack Size: ", "Tamanho de Grupos de Monstros: "];
    private static readonly string[] MonsterRarityLabels = ["Monster Rarity: ", "Raridade de Monstros: "];
    private static readonly string[] EffectivenessLabels = ["Monster Effectiveness: ", "Efetividade dos Monstros: "];
    private static readonly string[] DropLabels = ["Waystone Drop Chance: ", "Chance de obtenção de Pedra-guia: "];
    private static readonly string[] RevivesLabels = ["Revives Available: ", "Renascimentos Disponíveis: "];

    public static WaystoneStats ReadStats(ItemModel item)
    {
        int? Value(string[] labels) => item.ModLines
            .Select(l => labels.FirstOrDefault(p => l.StartsWith(p, StringComparison.OrdinalIgnoreCase)) is { } p ? ItemTextParser.FirstInt(l[p.Length..]) : null)
            .FirstOrDefault(v => v is not null);
        return new WaystoneStats(Value(RarityLabels) ?? 0, Value(PackLabels) ?? 0, Value(MonsterRarityLabels) ?? 0,
            Value(EffectivenessLabels) ?? 0, Value(DropLabels) ?? 0, Value(RevivesLabels));
    }

    [GeneratedRegex(@"^(Unidentified|N[ãa]o Identificad[oa])$", RegexOptions.IgnoreCase)]
    private static partial Regex Unidentified();

    public static MapRating? Rate(ItemModel item, StatIndex stats)
    {
        if (item.ModLines.Any(l => Unidentified().IsMatch(l))) return null; // no mods to read yet
        List<string> danger = [], special = [], others = [];
        int dangerPoints = 0, worst = 0, specialPoints = 0, unknown = 0;
        var lines = item.ModLines;
        for (var i = 0; i < lines.Count; i++)
        {
            var line = lines[i];
            if (line.StartsWith('{') || line.Contains(": ", StringComparison.Ordinal)) continue; // advanced-copy header, properties
            var mod = stats.Match(line);
            if (mod is null && i + 1 < lines.Count && stats.Match(line + "\n" + lines[i + 1]) is { } twoLines)
            {
                mod = twoLines;
                i++;
            }
            if (mod is null || !Weights.TryGetValue(mod.Ref, out var w))
            {
                if (mod is not null || line.Any(char.IsDigit) || i > 0 && lines[i - 1].StartsWith('{')) unknown++;
                continue;
            }
            var text = string.Format(CultureInfo.InvariantCulture, w.Text, Math.Abs(mod.Value ?? 1).ToString("0.#", CultureInfo.GetCultureInfo("pt-BR")));
            dangerPoints += w.Danger;
            specialPoints += w.Special;
            worst = Math.Max(worst, w.Danger);
            if (w.Danger > 0) danger.Add(text);
            if (w.Special > 0) special.Add(text);
            if (w is { Danger: 0, Special: 0 }) others.Add(text);
        }

        var s = ReadStats(item);
        var loot = new (string Name, int Value, int Good)[] { ("Item Rarity", s.ItemRarity, GoodItemRarity), ("Monster Rarity", s.MonsterRarity, GoodMonsterRarity),
                           ("Monster Effectiveness", s.Effectiveness, GoodEffectiveness), ("Pack Size", s.PackSize, GoodPackSize) };
        var lootLevel = loot.Any(l => l.Value >= l.Good) ? RatingLevel.High
            : loot.Sum(l => (double)l.Value / l.Good) >= 1 ? RatingLevel.Medium : RatingLevel.Low;
        return new MapRating(
            worst >= Deadly || dangerPoints >= 8 ? RatingLevel.High : dangerPoints >= 4 ? RatingLevel.Medium : RatingLevel.Low, danger,
            lootLevel, loot.Where(l => l.Value > 0).Select(l => $"{l.Name} +{l.Value}%").ToList(),
            specialPoints >= 2 ? RatingLevel.High : specialPoints == 1 ? RatingLevel.Medium : RatingLevel.Low, special,
            null, others, null, unknown) { Waystone = s };
    }
}
