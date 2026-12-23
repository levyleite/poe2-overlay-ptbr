using Poe2Overlay.Core.Capture;

namespace Poe2Overlay.Vision.Tests;

/// <summary>Real 1920×1080 stash tabs (cropped to <see cref="StashLocator.TabArea"/>), checked by eye.</summary>
public class StashTests
{
    private static readonly string Dir = Path.Combine(AppContext.BaseDirectory, "Fixtures");
    private static readonly PixelRect Area = StashLocator.TabArea(0, 0, 1080);

    private static Task<PixelImage> Tab(string name) => ImageCodec.LoadAsync(Path.Combine(Dir, $"real-stash-{name}-1080p.png"));

    [Theory]
    [InlineData("currency", 26)]
    [InlineData("abyss", 10)]
    [InlineData("ritual", 1)]
    public async Task Finds_every_occupied_slot_of_a_special_tab(string tab, int slots)
    {
        var grid = StashLocator.Locate(await Tab(tab), Area);
        Assert.NotNull(grid);
        Assert.False(grid.IsRegular);
        Assert.Equal(slots, grid.Columns);
        Assert.Equal(Area, grid.Bounds);
    }

    [Fact]
    public async Task Reads_items_and_stacks_of_the_currency_tab()
    {
        var candidates = new List<IconCandidate>();
        foreach (var file in Directory.GetFiles(Path.Combine(Dir, "icons"), "*.png"))
        {
            var name = Path.GetFileNameWithoutExtension(file).Replace('_', ' ');
            candidates.Add(new IconCandidate(name, name, file, false, IconFeature.FromIcon(await ImageCodec.LoadAsync(file))));
        }
        var image = await Tab("currency");
        var grid = StashLocator.Locate(image, Area)!;
        var cells = new InventoryScanner().Scan(image, grid, IconLibrary.FromCandidates(candidates));
        await new StackCountReader().ReadAsync(image, grid, cells);
        var found = cells.Where(c => c.Item is not null).Select(c => (c.Item!.RefName, c.StackSize)).ToList();

        (string, int)[] expected =
        [
            ("Orb of Transmutation", 118), ("Orb of Transmutation", 49), ("Orb of Alchemy", 23), ("Vaal Orb", 20),
            ("Orb of Augmentation", 68), ("Orb of Augmentation", 58), ("Orb of Augmentation", 2), ("Divine Orb", 3), ("Artificers Orb", 28),
            ("Regal Orb", 31), ("Regal Orb", 1), ("Armourers Scrap", 46), ("Blacksmiths Whetstone", 12),
            ("Exalted Orb", 32), ("Gemcutters Prism", 23), ("Chaos Orb", 8), ("Chaos Orb", 3),
        ];
        Assert.Equal(expected.Order(), found.Order());
    }

    [Theory]
    [InlineData(0)]
    [InlineData(36)] // a tab inside a folder sits lower
    public void Finds_the_grid_of_a_normal_tab(int down)
    {
        var grid = StashLocator.Locate(Lines(12, down), Area);
        Assert.NotNull(grid);
        Assert.Equal((12, 12), (grid.Columns, grid.Rows));
        Assert.InRange(grid.Top, 126 + down - 2.5, 126 + down + 2.5);
        Assert.InRange(grid.Left, 14.5, 19.5);
    }

    [Fact]
    public void Tells_a_quad_tab_from_a_normal_one()
    {
        var grid = StashLocator.Locate(Lines(24, 0), Area);
        Assert.Equal((24, 24), (grid!.Columns, grid.Rows));
    }

    [Fact]
    public void No_stash_open() => Assert.Null(StashLocator.Locate(Lines(0, 0), Area));

    /// <summary>A dark tab with the thin lines of an n×n grid (632 px wide at 17,126 on screen).</summary>
    private static PixelImage Lines(int n, int down)
    {
        var px = new byte[Area.Width * Area.Height * 4];
        for (var y = 0; y < Area.Height; y++)
        for (var x = 0; x < Area.Width; x++)
        {
            double gx = x + Area.X - 17, gy = y + Area.Y - 126 - down, cell = n == 0 ? 0 : 632.0 / n;
            var line = n > 0 && gx is >= 0 and <= 633 && gy is >= 0 and <= 633 && (gx % cell < 1 || gy % cell < 1);
            var o = (y * Area.Width + x) * 4;
            px[o] = px[o + 1] = px[o + 2] = line ? (byte)45 : (byte)10;
            px[o + 3] = 255;
        }
        return new PixelImage(Area.Width, Area.Height, px);
    }
}
