using Poe2Overlay.Core.Capture;

namespace Poe2Overlay.Vision.Tests;

/// <summary>
/// Synthetic inventory built from the real icons: drawn smaller than the cell, darker, with noise,
/// grid lines and a fake stack number in the corner. Real screenshots will replace this as fixtures.
/// </summary>
public class ScannerTests
{
    private static readonly string IconDir = Path.Combine(AppContext.BaseDirectory, "Fixtures", "icons");

    private static async Task<(IconLibrary Lib, Dictionary<string, PixelImage> Icons)> Library()
    {
        var icons = new Dictionary<string, PixelImage>();
        var candidates = new List<IconCandidate>();
        foreach (var file in Directory.GetFiles(IconDir, "*.png").OrderBy(f => f))
        {
            var name = Path.GetFileNameWithoutExtension(file).Replace('_', ' ');
            var img = await ImageCodec.LoadAsync(file);
            icons[name] = img;
            candidates.Add(new IconCandidate(name, name, file, false, IconFeature.FromIcon(img)));
        }
        return (IconLibrary.FromCandidates(candidates), icons);
    }

    private static PixelImage Compose(GridSpec grid, Dictionary<(int, int), PixelImage> placed, int seed)
    {
        var b = grid.Bounds;
        var px = new byte[b.Width * b.Height * 4];
        var rnd = new Random(seed);
        for (var y = 0; y < b.Height; y++)
        for (var x = 0; x < b.Width; x++)
        {
            var o = (y * b.Width + x) * 4;
            var onLine = (x + 0.5) % grid.CellWidth < 1.2 || (y + 0.5) % grid.CellHeight < 1.2;
            byte v = onLine ? (byte)45 : (byte)14;
            px[o] = (byte)(v + 8); px[o + 1] = v; px[o + 2] = v; px[o + 3] = 255;
        }

        foreach (var ((col, row), icon) in placed)
        {
            var cell = grid.CellOnScreen(col, row);
            var size = (int)(grid.CellWidth * 0.94);
            var ox = cell.X - b.X + (cell.Width - size) / 2;
            var oy = cell.Y - b.Y + (cell.Height - size) / 2;
            for (var y = 0; y < size; y++)
            for (var x = 0; x < size; x++)
            {
                var sx = x * icon.Width / size;
                var sy = y * icon.Height / size;
                var s = (sy * icon.Width + sx) * 4;
                var a = icon.Bgra[s + 3] / 255.0;
                var d = ((oy + y) * b.Width + ox + x) * 4;
                for (var c = 0; c < 3; c++)
                {
                    var v = icon.Bgra[s + c] * 0.85 * a + px[d + c] * (1 - a) + rnd.Next(-8, 9);
                    px[d + c] = (byte)Math.Clamp(v, 0, 255);
                }
            }
            // fake stack-size digits in the top-left corner
            for (var y = 3; y < 13; y++)
            for (var x = 4; x < 18; x++)
            {
                var d = ((cell.Y - b.Y + y) * b.Width + cell.X - b.X + x) * 4;
                if ((x + y) % 3 != 0) { px[d] = px[d + 1] = px[d + 2] = 235; }
            }
        }
        return new PixelImage(b.Width, b.Height, px);
    }

    [Fact]
    public async Task Recognizes_icons_and_empty_cells_in_a_synthetic_inventory()
    {
        var (lib, icons) = await Library();
        var grid = new GridSpec(1271.3, 588.7, 52.6, 52.6, 12, 5);
        var names = icons.Keys.ToList();
        var placed = new Dictionary<(int, int), PixelImage>();
        var expected = new Dictionary<(int, int), string>();
        var k = 0;
        for (var row = 0; row < 5; row++)
        for (var col = 0; col < 12; col++)
        {
            if ((col + row) % 3 == 1) continue; // leave some cells empty
            var name = names[k++ % names.Count];
            placed[(col, row)] = icons[name];
            expected[(col, row)] = name;
        }

        var image = Compose(grid, placed, seed: 7);
        var cells = new InventoryScanner().Scan(image, grid, lib);

        foreach (var c in cells)
        {
            if (expected.TryGetValue((c.Column, c.Row), out var name))
            {
                Assert.False(c.Empty, $"({c.Column},{c.Row}) deveria ter {name}");
                Assert.True(c.Item?.RefName == name, $"({c.Column},{c.Row}) esperado {name}, veio {c.Item?.RefName ?? "nada"} (score {c.Score:0.00}/{c.SecondScore:0.00})");
            }
            else
            {
                Assert.True(c.Empty, $"({c.Column},{c.Row}) deveria estar vazio");
            }
        }
    }

    [Fact]
    public void Grid_from_cell_centres()
    {
        var g = GridSpec.FromCellCenters(1297, 615, 1876, 825, 12, 5);
        Assert.Equal(52.636, g.CellWidth, 2);
        Assert.Equal(52.5, g.CellHeight, 2);
        Assert.Equal(1297 - g.CellWidth / 2, g.Left, 3);
    }

    [Fact]
    public void Upscale_keeps_size_ratio()
    {
        var img = new PixelImage(4, 3, new byte[4 * 3 * 4]);
        var up = StackCountReader.Upscale(img, 3);
        Assert.Equal((12, 9), (up.Width, up.Height));
    }
}

/// <summary>Real 1920×1080 inventory (2026-12-19), checked by eye: the 1×1 items and their stack sizes.</summary>
public class RealInventoryTests
{
    [Fact]
    public async Task Reads_items_and_stack_sizes_from_a_real_screenshot()
    {
        var dir = Path.Combine(AppContext.BaseDirectory, "Fixtures");
        var candidates = new List<IconCandidate>();
        foreach (var file in Directory.GetFiles(Path.Combine(dir, "icons"), "*.png"))
        {
            var name = Path.GetFileNameWithoutExtension(file).Replace('_', ' ');
            candidates.Add(new IconCandidate(name, name, file, false, IconFeature.FromIcon(await ImageCodec.LoadAsync(file))));
        }
        var image = await ImageCodec.LoadAsync(Path.Combine(dir, "real-inventory-1080p.png"));
        var grid = new GridSpec(1269.75, 590, 52.75, 52.6, 12, 5);

        var cells = new InventoryScanner().Scan(image, grid, IconLibrary.FromCandidates(candidates));
        await new StackCountReader().ReadAsync(image, grid, cells);
        var found = cells.Where(c => c.Item is not null).ToDictionary(c => (c.Column, c.Row), c => (c.Item!.RefName, c.StackSize));

        var expected = new Dictionary<(int, int), (string, int)>
        {
            [(0, 0)] = ("Scroll of Wisdom", 30),
            [(2, 0)] = ("Medveds Crest of the Circle", 1),
            [(3, 0)] = ("Chaos Orb", 1),
            [(0, 1)] = ("Voranas Saga", 1),
            [(3, 1)] = ("Armourers Scrap", 1),
            [(2, 2)] = ("Verisium", 207),
            [(3, 2)] = ("Orb of Alchemy", 1),
            [(1, 3)] = ("Rune of Culmination", 1),
            [(2, 3)] = ("Exalted Orb", 3),
            [(0, 4)] = ("Blacksmiths Whetstone", 7),
            [(1, 4)] = ("Regal Orb", 1),
            [(4, 4)] = ("Gemcutters Prism", 3),
        };
        foreach (var (pos, want) in expected)
        {
            Assert.True(found.TryGetValue(pos, out var got), $"{pos}: esperado {want}, não reconhecido");
            Assert.Equal(want, got);
        }
        // Big items (wands, shield, flask, helmet), jewels and the waystone must not become currency.
        var extra = cells.Where(c => c.Item is not null && !expected.ContainsKey((c.Column, c.Row)))
                         .Select(c => $"({c.Column},{c.Row}) {c.Item!.RefName} {c.Score:0.00}/{c.SecondScore:0.00}");
        Assert.True(found.Count == expected.Count, "falso positivo: " + string.Join("; ", extra));
    }
}

public class TierAndStackTests
{
    private static async Task<List<IconCandidate>> CandidatesAsync(string dir)
    {
        // icon families shared by Greater / Perfect versions, as the real library builds them
        var families = new Dictionary<string, string[]>
        {
            ["Exalted Orb"] = ["Exalted Orb", "Greater Exalted Orb", "Perfect Exalted Orb"],
            ["Chaos Orb"] = ["Chaos Orb", "Greater Chaos Orb", "Perfect Chaos Orb"],
            ["Regal Orb"] = ["Regal Orb", "Greater Regal Orb", "Perfect Regal Orb"],
            ["Orb of Transmutation"] = ["Orb of Transmutation", "Greater Orb of Transmutation", "Perfect Orb of Transmutation"],
            ["Orb of Augmentation"] = ["Orb of Augmentation", "Greater Orb of Augmentation", "Perfect Orb of Augmentation"],
            ["Uncut Skill Gem"] = Levels("Uncut Skill Gem"),
            ["Uncut Support Gem"] = Levels("Uncut Support Gem"),
            ["Uncut Spirit Gem"] = Levels("Uncut Spirit Gem"),
        };
        var candidates = new List<IconCandidate>();
        foreach (var file in Directory.GetFiles(Path.Combine(dir, "icons"), "*.png"))
        {
            var name = Path.GetFileNameWithoutExtension(file).Replace('_', ' ');
            var tiers = families.TryGetValue(name, out var f) ? IconLibrary.TiersOf(f.Select(n => (n, n))) : null;
            candidates.Add(new IconCandidate(name, name, file, tiers is not null, IconFeature.FromIcon(await ImageCodec.LoadAsync(file)), tiers));
        }
        return candidates;
    }

    private static string[] Levels(string gem) => Enumerable.Range(1, 20).Select(l => $"{gem} (Level {l})").ToArray();

    [Theory]
    [InlineData("XX", 20)]
    [InlineData("XVIII", 18)]
    [InlineData("XIV", 14)]
    [InlineData("IX", 9)]
    [InlineData("III", 3)]
    [InlineData("VV", -1)]
    public void Roman_numerals(string text, int value) => Assert.Equal(value, TierNumeralReader.Roman(text));

    [Fact]
    public async Task Reads_gem_levels_and_currency_tiers_on_a_real_inventory()
    {
        var found = await ScanAsync("real-inventory-gems-1080p.png");
        Assert.Equal(("Uncut Skill Gem (Level 20)", 1), found[(10, 0)]);
        Assert.Equal(("Uncut Skill Gem (Level 18)", 1), found[(6, 0)]);
        Assert.Equal(("Uncut Skill Gem (Level 17)", 1), found[(5, 0)]);
        Assert.Equal(("Uncut Support Gem (Level 5)", 1), found[(9, 4)]);
        Assert.Equal(("Perfect Orb of Transmutation", 1), found[(4, 0)]);
        Assert.Equal(("Greater Chaos Orb", 2), found[(3, 0)]);
        Assert.Equal(("Chaos Orb", 10), found[(1, 2)]);
    }

    private async Task<Dictionary<(int, int), (string, int)>> ScanAsync(string fixture)
    {
        var dir = Path.Combine(AppContext.BaseDirectory, "Fixtures");
        var candidates = await CandidatesAsync(dir);
        var image = await ImageCodec.LoadAsync(Path.Combine(dir, fixture));
        var grid = new GridSpec(1269.75, 590, 52.75, 52.6, 12, 5);
        var cells = new InventoryScanner().Scan(image, grid, IconLibrary.FromCandidates(candidates));
        await new StackCountReader().ReadAsync(image, grid, cells);
        return cells.Where(c => c.Item is not null).ToDictionary(c => (c.Column, c.Row), c => (c.Resolved.RefName, c.StackSize));
    }

    [Fact]
    public async Task Reads_tier_numerals_and_lone_stack_digits_on_a_real_inventory()
    {
        var dir = Path.Combine(AppContext.BaseDirectory, "Fixtures");
        var candidates = await CandidatesAsync(dir);
        var image = await ImageCodec.LoadAsync(Path.Combine(dir, "real-inventory-tiers-1080p.png"));
        var grid = new GridSpec(1269.75, 590, 52.75, 52.6, 12, 5);

        var cells = new InventoryScanner().Scan(image, grid, IconLibrary.FromCandidates(candidates));
        await new StackCountReader().ReadAsync(image, grid, cells);
        var found = cells.Where(c => c.Item is not null).ToDictionary(c => (c.Column, c.Row), c => (c.Resolved.RefName, c.StackSize));

        var expected = new Dictionary<(int, int), (string, int)>
        {
            [(0, 0)] = ("Scroll of Wisdom", 23),
            [(3, 1)] = ("Greater Orb of Transmutation", 4),
            [(7, 1)] = ("Perfect Exalted Orb", 1),
            [(4, 2)] = ("Greater Orb of Augmentation", 5),
            [(0, 3)] = ("Regal Orb", 13),
            [(3, 3)] = ("Chaos Orb", 5),
            [(0, 4)] = ("Blacksmiths Whetstone", 8),
            [(1, 4)] = ("Verisium", 671),
            [(2, 4)] = ("Divine Orb", 1),
            [(5, 4)] = ("Exalted Orb", 5),
        };
        foreach (var (pos, want) in expected)
        {
            Assert.True(found.TryGetValue(pos, out var got), $"{pos}: esperado {want}, não reconhecido");
            Assert.Equal(want, got);
        }
    }
}
