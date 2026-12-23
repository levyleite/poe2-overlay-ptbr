using Poe2Overlay.Core.Capture;

namespace Poe2Overlay.Vision.Tests;

/// <summary>Real 1920×1080 "War Spoils" window (2026-12-23): three look-alike Greater Essences, take one.</summary>
public class WarSpoilsTests
{
    private static readonly string Dir = Path.Combine(AppContext.BaseDirectory, "Fixtures");
    private static readonly GridSpec Grid = GridSpec.WarSpoils(0, 0, 1080);

    [Fact]
    public async Task Tells_the_three_essences_apart()
    {
        var candidates = new List<IconCandidate>();
        foreach (var file in Directory.GetFiles(Path.Combine(Dir, "icons"), "*.png"))
        {
            var name = Path.GetFileNameWithoutExtension(file).Replace('_', ' ');
            candidates.Add(new IconCandidate(name, name, file, false, IconFeature.FromIcon(await ImageCodec.LoadAsync(file))));
        }
        var image = await ImageCodec.LoadAsync(Path.Combine(Dir, "real-war-spoils-1080p.png"));
        var cells = new InventoryScanner().Scan(image, Grid, IconLibrary.FromCandidates(candidates));
        await new StackCountReader().ReadAsync(image, Grid, cells);

        Assert.Equal([(0, 0, "Greater Essence of Abrasion", 1), (0, 1, "Greater Essence of Seeking", 1), (0, 2, "Greater Essence of Battle", 1)],
            cells.Where(c => !c.Empty).Select(c => (c.Column, c.Row, c.Item?.RefName ?? "?", c.StackSize)));
    }

    [Fact]
    public async Task Is_told_apart_from_the_Ritual_window()
    {
        var war = await ImageCodec.LoadAsync(Path.Combine(Dir, "real-war-spoils-1080p.png"));
        Assert.True(GridDetector.LineScore(war, Grid) > 0.7);

        // both windows cover the same place on screen: each picture must only match its own grid
        var ritual = GridSpec.RitualFavours(0, 0, 1080);
        Assert.False(GridDetector.LineScore(war, ritual, Grid.Bounds) >= GridDetector.OpenThreshold);
        var ritualImage = await ImageCodec.LoadAsync(Path.Combine(Dir, "real-ritual-1080p.png"));
        Assert.False(GridDetector.IsOpen(ritualImage.Crop(Grid.Bounds.RelativeTo(ritual.Bounds)), Grid));
    }
}
