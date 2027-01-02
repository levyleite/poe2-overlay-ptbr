using Poe2Overlay.Features;
using Poe2Overlay.Features.PriceCheck;
using Poe2Overlay.Pricing;

namespace Poe2Overlay.Pricing.Tests;

/// <summary>Recorded poe.ninja responses (Conquerors of Wraeclast, 2026-12-19); no network.</summary>
public class PriceBookTests
{
    private static string Fixture(string name) => File.ReadAllText(Path.Combine(AppContext.BaseDirectory, "Fixtures", name));

    private static PriceBook Book()
    {
        var book = new PriceBook("Conquerors of Wraeclast");
        book.AddExchangeOverview("Currency", Fixture("ninja-currency.json"));
        book.AddItemOverview("UniqueArmours", Fixture("ninja-unique-armours.json"));
        return book;
    }

    [Fact]
    public void Reads_rates_and_stackables()
    {
        var book = Book();
        Assert.True(book.ExaltedPerDivine > 0);
        Assert.True(book.TryGetStackable("Exalted Orb", out var ex));
        Assert.Equal("exalted", ex.Id);
        // 1 Exalted, priced in Divine, converts back to ~1 Exalted.
        Assert.InRange(ex.DivineValue * book.ExaltedPerDivine, 0.9, 1.1);
    }

    [Fact]
    public void Divine_is_present_at_one()
    {
        Assert.True(Book().TryGetStackable("Divine Orb", out var div));
        Assert.Equal(1.0, div.DivineValue);
    }

    [Fact]
    public void Unique_prefers_uncorrupted_most_listed()
    {
        Assert.True(Book().TryGetUnique("Temporalis", "Silk Robe", corrupted: false, out var u));
        Assert.Equal("Silk Robe", u.BaseType);
        Assert.False(u.Corrupted);
    }

    [Theory]
    [InlineData(0.5, 300, "150 Ex")]
    [InlineData(0.0209, 300, "6,27 Ex")]
    [InlineData(1.456, 300, "1,46 Div")]
    [InlineData(1440, 300, "1.440 Div")]
    public void Formats_prices_pt_BR(double div, double exPerDiv, string expected) =>
        Assert.Equal(expected, PriceFormatter.Format(div, exPerDiv));

    [Fact]
    public void End_to_end_pt_stack_price()
    {
        var data = OverlayData.Load();
        var book = Book();
        var service = new PriceCheckService(data.Parser, data.Indexes, () => book);
        var text = "Classe do Item: Itens Empilháveis\nRaridade: Moeda\nOrbe Exaltado\n--------\nTamanho da Pilha: 12/20\n";

        var r = service.Check(text);

        Assert.Equal(PriceCheckStatus.Priced, r.Status);
        Assert.Equal("Exalted Orb", r.EnglishName);
        Assert.Equal(12, r.StackSize);
        Assert.NotNull(r.StackPrice);
    }

    [Fact]
    public void Rare_is_reported_as_not_priced()
    {
        var data = OverlayData.Load();
        var book = Book();
        var r = new PriceCheckService(data.Parser, data.Indexes, () => book)
            .Check("Classe do Item: Anéis\nRaridade: Raro\nVórtice Sombrio\nAnel de Rubi\n--------\nNível do Item: 80\n");
        Assert.Equal(PriceCheckStatus.NotPriced, r.Status);
        Assert.Null(r.Map);
    }

    [Theory]
    [InlineData("Magic", "Challenger's Ritual Tablet of Omens", "Ritual Favours in Map have 50% increased chance to be Omens")]
    [InlineData("Rare", "Cyclopean Challenge\nRitual Tablet", "Ritual Favours in Map have 50% increased chance to be Omens")]
    public void Tablet_is_rated_and_searched_on_the_trade_site(string rarity, string name, string mod)
    {
        var data = OverlayData.Load();
        var book = Book();
        var r = new PriceCheckService(data.Parser, data.Indexes, () => book, data.Stats)
            .Check($"Item Class: Tablet\nRarity: {rarity}\n{name}\n--------\nItem Level: 79\n--------\n{mod}\n");
        Assert.Equal("Ritual Tablet", r.EnglishName);
        Assert.NotNull(r.Trade);
        Assert.Equal(Poe2Overlay.Domain.Items.RatingLevel.High, r.Map?.Special);
    }

    [Theory]
    [InlineData("Item Class: Waystones\nRarity: Rare\nForgotten Navigation\nWaystone (Tier 15)\n--------\nRevives Available: 0\nItem Rarity: +42%\nPack Size: +25%\n--------\nItem Level: 79\n--------\nMonsters are Armoured\n-8% maximum Player Resistances\n")]
    [InlineData("Item Class: Waystones\nRarity: Magic\nArmoured Waystone (Tier 15) of Exposure\n--------\nRevives Available: 0\nItem Rarity: +42%\nPack Size: +25%\n--------\nItem Level: 79\n--------\nMonsters are Armoured\n-8% maximum Player Resistances\n")]
    [InlineData("Classe do Item: Pedras-guia\nRaridade: Raro\nNome Qualquer\nPedra-guia (Nível 15)\n--------\nRenascimentos Disponíveis: 0\nRaridade de Itens: +42%\nTamanho de Grupos de Monstros: +25%\n--------\nNível do Item: 79\n")]
    public void Waystone_is_rated_and_searched_by_its_drop_bonuses(string text)
    {
        var data = OverlayData.Load();
        var book = Book();
        var r = new PriceCheckService(data.Parser, data.Indexes, () => book, data.Stats).Check(text);
        Assert.Equal("Waystone (Tier 15)", r.EnglishName);
        Assert.Empty(r.Trade!.Mods);
        Assert.Equal(new Dictionary<string, int> { ["map_iir"] = 42, ["map_packsize"] = 25 }, r.Trade.MapBonuses);
        Assert.Equal(Poe2Overlay.Domain.Items.RatingLevel.High, r.Map?.Loot);
    }

    [Fact]
    public void Plain_tablet_has_the_price_of_its_base()
    {
        var data = OverlayData.Load();
        var book = Book();
        book.AddItemOverview("PrecursorTablets", """{"lines":[{"name":"Ritual Tablet","baseType":"Ritual Tablet","variant":"Rare","primaryValue":9,"listingCount":900},{"name":"Ritual Tablet","baseType":"Ritual Tablet","variant":"Normal","primaryValue":0.5,"listingCount":300}]}""");
        var r = new PriceCheckService(data.Parser, data.Indexes, () => book, data.Stats)
            .Check("Classe do Item: Tábua\nRaridade: Normal\nTábua de Ritual\n--------\nNível do Item: 79\n");
        Assert.Equal(0.5, r.UnitDivine);
        Assert.Null(r.Map);
    }
}

public class RateSnapshotTests
{
    [Fact]
    public void First_rates_snapshot_wins()
    {
        var book = new PriceBook("x");
        book.AddExchangeOverview("Currency", """{"core":{"rates":{"exalted":300.0},"primary":"divine"},"items":[],"lines":[]}""");
        book.AddItemOverview("UniqueArmours", """{"core":{"rates":{"exalted":272.9}},"lines":[]}""");
        Assert.Equal(300.0, book.ExaltedPerDivine);
    }
}
