using Poe2Overlay.Core.Capture;

namespace Poe2Overlay.Vision.Tests;

/// <summary>Real 1920×1080 Ritual "Favours" window (2026-12-23): two omens and six pieces of equipment.</summary>
public class RitualTests
{
    private static readonly string Dir = Path.Combine(AppContext.BaseDirectory, "Fixtures");
    private static readonly GridSpec Grid = GridSpec.RitualFavours(0, 0, 1080);

    [Fact]
    public async Task Finds_only_the_two_omens()
    {
        var candidates = new List<IconCandidate>();
        foreach (var file in Directory.GetFiles(Path.Combine(Dir, "icons"), "*.png"))
        {
            var name = Path.GetFileNameWithoutExtension(file).Replace('_', ' ');
            candidates.Add(new IconCandidate(name, name, file, false, IconFeature.FromIcon(await ImageCodec.LoadAsync(file))));
        }
        var image = await ImageCodec.LoadAsync(Path.Combine(Dir, "real-ritual-1080p.png"));
        var cells = new InventoryScanner().Scan(image, Grid, IconLibrary.FromCandidates(candidates));
        await new StackCountReader().ReadAsync(image, Grid, cells);

        var found = cells.Where(c => c.Item is not null).Select(c => (c.Column, c.Row, c.Item!.RefName, c.StackSize));
        Assert.Equal([(0, 8, "Omen of Refreshment", 1), (0, 9, "Omen of Refreshment", 1)], found);
    }

    [Fact]
    public async Task Detects_the_open_window()
    {
        var image = await ImageCodec.LoadAsync(Path.Combine(Dir, "real-ritual-1080p.png"));
        var score = GridDetector.LineScore(image, Grid);
        Assert.True(score > 0.7, $"score {score:0.00}");
    }

    [Fact]
    public async Task Does_not_take_other_images_for_the_window()
    {
        // same picture, half a cell off: the lines are not where the window would have them
        var image = await ImageCodec.LoadAsync(Path.Combine(Dir, "real-ritual-1080p.png"));
        var shifted = Grid with { Left = Grid.Left + Grid.CellWidth / 2, Top = Grid.Top + Grid.CellHeight / 2, Columns = 11, Rows = 9 };
        var cropped = image.Crop(shifted.Bounds.RelativeTo(Grid.Bounds));
        var score = GridDetector.LineScore(cropped, shifted);
        Assert.True(score < 0.3, $"score {score:0.00}");

        var noise = new byte[Grid.Bounds.Width * Grid.Bounds.Height * 4];
        new Random(3).NextBytes(noise);
        Assert.False(GridDetector.IsOpen(new PixelImage(Grid.Bounds.Width, Grid.Bounds.Height, noise), Grid));
    }

    [Fact]
    public void Union_and_relative_rectangles()
    {
        var a = new PixelRect(50, 145, 500, 575);
        var u = a.Union(new PixelRect(306, 266, 632, 527));
        Assert.Equal(new PixelRect(50, 145, 888, 648), u);
        Assert.Equal(new PixelRect(0, 0, 500, 575), a.RelativeTo(u));
    }
}
