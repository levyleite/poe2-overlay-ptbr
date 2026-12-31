using Poe2Overlay.Core.Capture;
using Poe2Overlay.Pricing;

namespace Poe2Overlay.Vision.Tests;

/// <summary>
/// Uniques in two real 1920×1080 Ritual windows (2026-12-23 and 2026-12-31). The fixture icons are the ten uniques
/// on screen plus, for each one, the closest look-alikes of the same size among all the uniques of the game.
/// </summary>
public class UniqueTests
{
    private static readonly string Dir = Path.Combine(AppContext.BaseDirectory, "Fixtures");
    private static readonly GridSpec Grid = GridSpec.RitualFavours(0, 0, 1080);

    private static readonly (int, int, int, int, string)[] First =
    [
        (0, 0, 2, 3, "The Black Doubt"), (2, 0, 2, 4, "Dionadair"), (0, 3, 2, 3, "Vow of Naoma"),
        (2, 4, 2, 3, "Deathrattle"), (0, 6, 2, 2, "Caged Mammoth"), (2, 7, 2, 3, "The Sunken Vessel"),
    ];
    private static readonly (int, int, int, int, string)[] Second =
        [(0, 0, 2, 4, "Chober Chaber"), (0, 4, 2, 3, "Death's Hand"), (0, 7, 2, 1, "Keelhaul"), (0, 8, 1, 1, "Arakaali's Gift")];

    private static async Task<UniqueLibrary> LibraryAsync(string? without = null)
    {
        var icons = new List<(UniqueIcon, UniqueFeature)>();
        foreach (var icon in UniqueLibrary.ReadList(UniqueLibrary.DefaultListPath))
        {
            var file = Path.Combine(Dir, "unique-icons", icon.Names[0].Name.Replace(' ', '_') + ".png");
            if (icon.Names[0].Name == without || !File.Exists(file)) continue;
            icons.Add((icon, UniqueFeature.FromIcon(await ImageCodec.LoadAsync(file), icon.Width, icon.Height)));
        }
        return UniqueLibrary.FromIcons(icons);
    }

    private static Task<PixelImage> Image(string name) => ImageCodec.LoadAsync(Path.Combine(Dir, name));

    [Fact]
    public async Task Names_every_unique_on_screen()
    {
        var library = await LibraryAsync();
        Assert.True(library.Count >= 25);
        foreach (var (file, expected) in new[] { ("real-ritual-1080p.png", First), ("real-ritual-uniques-1080p.png", Second) })
        {
            var found = UniqueFinder.Find(await Image(file), Grid, library);
            Assert.Equal(expected, found.Select(u => (u.Column, u.Row, u.Width, u.Height, u.Icon?.Names[0].Name ?? "?")));
        }
    }

    [Fact]
    public async Task Never_gives_the_name_of_a_look_alike()
    {
        foreach (var (file, expected) in new[] { ("real-ritual-1080p.png", First), ("real-ritual-uniques-1080p.png", Second) })
        {
            var image = await Image(file);
            foreach (var (col, row, w, h, name) in expected)
            {
                var found = UniqueFinder.Find(image, Grid, await LibraryAsync(without: name));
                var match = Assert.Single(found, u => u.Column == col && u.Row == row);
                Assert.True(match.Icon is null, $"{name} read as {match.Icon?.Names[0].Name} ({match.Score:0.00})");
            }
        }
    }

    [Fact]
    public async Task Finds_the_frames_while_the_icons_are_loading()
    {
        var found = UniqueFinder.Find(await Image("real-ritual-uniques-1080p.png"), Grid, library: null);
        Assert.Equal(4, found.Count);
        Assert.All(found, u => Assert.Null(u.Icon));
    }

    [Fact]
    public async Task Sees_no_unique_where_there_is_none()
    {
        var library = await LibraryAsync();
        Assert.Empty(UniqueFinder.Find(await Image("real-war-spoils-1080p.png"), GridSpec.WarSpoils(0, 0, 1080), library));
        var inventory = new GridSpec(1269.75, 590, 52.75, 52.6, 12, 5);
        foreach (var file in new[] { "real-inventory-1080p.png", "real-inventory-gems-1080p.png", "real-inventory-tiers-1080p.png" })
            Assert.Empty(UniqueFinder.Find(await Image(file), inventory, library));
    }

    [Fact]
    public void Prices_the_plain_base_and_counts_what_has_no_price()
    {
        var book = new PriceBook("test");
        book.AddItemOverview("UniqueArmours", """
            {"core":{"rates":{"exalted":300}},"lines":[
              {"name":"The Hollow Mask","baseType":"Runemastered Mask","primaryValue":0.6,"listingCount":900},
              {"name":"The Hollow Mask","baseType":"Mask","primaryValue":0.001,"listingCount":20}]}
            """);
        var icon = new UniqueIcon([("The Hollow Mask", "Mask")], 2, 2, "url");
        var unpriced = icon with { Names = [("Nobody Sells It", "Mask")] };
        var v = InventoryPricer.Price([], book,
            [new(0, 0, 2, 2, icon, 0.95, 0.5), new(2, 0, 2, 2, null, 0.4, 0.3), new(4, 0, 2, 2, unpriced, 0.95, 0.5)]);

        var label = Assert.Single(v.Labels);
        Assert.Equal(("The Hollow Mask", 0.001, 2, 2), (label.RefName, label.TotalDivine, label.Width, label.Height));
        Assert.Equal(2, v.UniquesWithoutPrice);
    }

    [Fact]
    public void The_bundled_list_is_complete_and_prefers_plain_bases()
    {
        var list = UniqueLibrary.ReadList(UniqueLibrary.DefaultListPath);
        Assert.True(list.Count > 500);
        Assert.All(list, i => Assert.InRange(i.Width * i.Height, 1, 8));
        Assert.Contains(list, i => i.Names[0] == ("Death's Hand", "Clasped Sceptre") && (i.Width, i.Height) == (2, 3));
        // an upgraded base can cost hundreds of times more; it is only listed when it has a picture of its own
        Assert.True(list.Count(i => i.Names.Any(n => n.Base.StartsWith("Runemastered ") || n.Base.StartsWith("Runeforged "))) <= 1);
    }
}
