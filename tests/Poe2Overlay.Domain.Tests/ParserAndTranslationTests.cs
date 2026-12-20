using Poe2Overlay.Domain.Items;
using Poe2Overlay.Domain.Localization;
using Poe2Overlay.Domain.Text;
using Poe2Overlay.Domain.Translation;

namespace Poe2Overlay.Domain.Tests;

public class ParserAndTranslationTests
{
    private static readonly string DataDir = Path.Combine(AppContext.BaseDirectory, "data", "ee2");
    private static readonly Lazy<ItemTextParser> Parser = new(() => new ItemTextParser(
        new[] { "pt", "en" }.Select(l => ClientStrings.Load(l, Path.Combine(DataDir, l, "client_strings.js")))));
    private static readonly Lazy<ItemNameIndex> Pt = new(() => ItemNameIndex.Load("pt", Path.Combine(DataDir, "pt", "items.ndjson")));

    private static ItemModel ParseFixture(string name)
    {
        var text = File.ReadAllText(Path.Combine(AppContext.BaseDirectory, "Fixtures", name));
        Assert.True(Parser.Value.TryParse(text, out var item, out var error), error);
        return item;
    }

    [Fact]
    public void ClientStrings_pt_has_headers()
    {
        var pt = ClientStrings.Load("pt", Path.Combine(DataDir, "pt", "client_strings.js"));
        Assert.Equal("Classe do Item: ", pt.ItemClass);
        Assert.Equal("Raridade: ", pt.Rarity);
        Assert.Equal("Tamanho da Pilha: ", pt.StackSize);
    }

    [Fact]
    public void Parses_pt_currency_stack()
    {
        var item = ParseFixture("pt-orbe-exaltado.txt");
        Assert.Equal("pt", item.Language);
        Assert.Equal(ItemRarity.Currency, item.Rarity);
        Assert.Equal("Orbe Exaltado", item.Name);
        Assert.Equal(12, item.StackSize);
        Assert.Equal(20, item.MaxStackSize);
    }

    [Fact]
    public void Parses_pt_magic_jewel_advanced_copy()
    {
        var item = ParseFixture("pt-joia-magica.txt");
        Assert.Equal(ItemRarity.Magic, item.Rarity);
        Assert.Equal("Joias", item.ItemClass);
        Assert.Equal("Esmeralda Picotante do Prolongamento", item.Name);
        Assert.Null(item.BaseType);
        Assert.Equal(81, item.ItemLevel);
        Assert.Contains("Dano com arcos aumentado em 13(6-16)%", item.ModLines);
    }

    [Theory]
    [InlineData("pt-joia-magica.txt")]
    [InlineData("pt-unico.txt")]
    public void Plain_copy_without_mod_tiers_parses_the_same(string fixture)
    {
        // Ctrl+C (no Alt) omits the "{ ... }" tier lines and the "(6-16)" ranges
        var advanced = File.ReadAllText(Path.Combine(AppContext.BaseDirectory, "Fixtures", fixture));
        var plain = string.Join("\n", advanced.Replace("\r", "").Split('\n').Where(l => !l.TrimStart().StartsWith('{')))
                          .Replace("(6-16)", "");
        var a = ParseFixture(fixture);
        Assert.True(Parser.Value.TryParse(plain, out var b, out var error), error);
        Assert.Equal(a.Rarity, b.Rarity);
        Assert.Equal(a.Name, b.Name);
        Assert.Equal(a.BaseType, b.BaseType);
        Assert.Equal(a.ItemLevel, b.ItemLevel);
        Assert.Equal(a.Corrupted, b.Corrupted);
    }

    [Fact]
    public void Parses_pt_unique_ignoring_requirement_level()
    {
        var item = ParseFixture("pt-unico.txt");
        Assert.Equal(ItemRarity.Unique, item.Rarity);
        Assert.Equal("Temporalis", item.Name);
        Assert.Equal("Traje de Seda", item.BaseType);
        Assert.Equal(79, item.ItemLevel);
        Assert.Null(item.GemLevel);
        Assert.True(item.Corrupted);
    }

    [Fact]
    public void Parses_en_with_thousands_separator()
    {
        var item = ParseFixture("en-orb.txt");
        Assert.Equal("en", item.Language);
        Assert.Equal(1234, item.StackSize);
        Assert.Equal(5000, item.MaxStackSize);
    }

    [Theory]
    [InlineData("1.234/5.000", 1234, 5000)]
    [InlineData("7/10", 7, 10)]
    [InlineData("3", 3, null)]
    public void Stack_size_formats(string value, int stack, int? max) =>
        Assert.Equal((stack, max), ItemTextParser.ParseStack(value));

    [Fact]
    public void Rejects_non_item_text() =>
        Assert.False(Parser.Value.TryParse("olá mundo", out _, out _));

    [Theory]
    [InlineData("Orbe Exaltado", "Exalted Orb")]
    [InlineData("orbe exaltado", "Exalted Orb")]
    [InlineData("Diário da Expedição", "Expedition Logbook")]
    [InlineData("Diario da Expedicao", "Expedition Logbook")]
    [InlineData("Gema de Habilidade Bruta (Nível 1)", "Uncut Skill Gem (Level 1)")]
    public void Translates_pt_to_english(string pt, string en)
    {
        Assert.True(Pt.Value.TryFind(pt, ItemNameIndex.NsItem, out var entry));
        Assert.Equal(en, entry.RefName);
    }

    [Fact]
    public void Translates_unique_and_base()
    {
        Assert.True(Pt.Value.TryFindInNamespace("Temporalis", ItemNameIndex.NsUnique, out var u));
        Assert.Equal("Silk Robe", u.UniqueBase);
        Assert.True(Pt.Value.TryFindInNamespace("Traje de Seda", ItemNameIndex.NsItem, out var b));
        Assert.Equal("Silk Robe", b.RefName);
    }

    [Fact]
    public void Finds_base_inside_magic_name()
    {
        var found = Pt.Value.FindContainedBase("Esmeralda Picotante do Prolongamento");
        Assert.NotNull(found);
        Assert.Equal("Emerald", found!.RefName);
    }

    [Theory]
    [InlineData("  Orbe   Exaltado ", "orbe exaltado")]
    [InlineData("Diário da Expedição", "diario da expedicao")]
    [InlineData("Aldur’s Legacy", "aldur's legacy")]
    public void Normalizes(string input, string expected) => Assert.Equal(expected, TextNormalizer.Normalize(input));
}
