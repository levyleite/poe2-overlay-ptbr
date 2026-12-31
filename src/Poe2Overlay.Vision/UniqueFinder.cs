using Poe2Overlay.Core.Capture;

namespace Poe2Overlay.Vision;

/// <param name="Icon">Null when the frame of a unique is there but no icon matches well enough.</param>
public sealed record UniqueMatch(int Column, int Row, int Width, int Height, UniqueIcon? Icon, double Score, double SecondScore)
{
    public bool Covers(int column, int row) => column >= Column && column < Column + Width && row >= Row && row < Row + Height;
}

/// <summary>
/// Finds unique items in an item grid ALREADY captured. The game draws an orange ornament on the top-left and bottom-right
/// corners of a unique, which gives its place and size; only the icons of that size are compared.
/// Measured on two real Ritual windows: the right icon scores 0.90+, the runner-up at most 0.61.
/// </summary>
public static class UniqueFinder
{
    public const double MinScore = 0.75, MinMargin = 0.10;

    /// <summary>Share of orange pixels in the corner. Ornaments measure 0.27 to 0.58, anything else up to 0.10.</summary>
    private const double MinOrange = 0.20;
    private const int MaxWidth = 4, MaxHeight = 4;

    /// <param name="library">Null while the icons are still loading: the uniques are found but not named.</param>
    public static IReadOnlyList<UniqueMatch> Find(PixelImage image, GridSpec grid, UniqueLibrary? library)
    {
        var found = new List<UniqueMatch>();
        if (!grid.IsRegular) return found;
        for (var row = 0; row < grid.Rows; row++)
        for (var col = 0; col < grid.Columns; col++)
        {
            if (found.Any(f => f.Covers(col, row)) || Orange(image, grid, col, row, bottomRight: false) < MinOrange) continue;
            UniqueMatch? best = null;
            for (var h = 1; h <= MaxHeight && row + h <= grid.Rows; h++)
            for (var w = 1; w <= MaxWidth && col + w <= grid.Columns; w++)
            {
                if (Orange(image, grid, col + w - 1, row + h - 1, bottomRight: true) < MinOrange) continue;
                var m = Match(image, grid, col, row, w, h, library);
                if (best is null || m.Score > best.Score) best = m;
            }
            if (best is not null) found.Add(best);
        }
        return found;
    }

    private static UniqueMatch Match(PixelImage image, GridSpec grid, int col, int row, int w, int h, UniqueLibrary? library)
    {
        var icons = library?.OfSize(w, h) ?? [];
        if (icons.Count == 0) return new UniqueMatch(col, row, w, h, null, -1, -1);

        var centreX = grid.Left - Math.Floor(grid.Left) + (col + w / 2.0) * grid.CellWidth;
        var centreY = grid.Top - Math.Floor(grid.Top) + (row + h / 2.0) * grid.CellHeight;
        var regions = new List<float[]>();
        foreach (var scale in (double[])[1.0, 0.96])
        for (var dy = -2; dy <= 2; dy += 2)
        for (var dx = -2; dx <= 2; dx += 2)
        {
            double rw = w * grid.CellWidth * scale, rh = h * grid.CellHeight * scale;
            regions.Add(UniqueFeature.Sample(image, centreX + dx - rw / 2, centreY + dy - rh / 2, rw, rh, w * UniqueFeature.N, h * UniqueFeature.N).Rgb);
        }

        var ranked = icons.AsParallel().Select(i => (i.Icon, Score: regions.Max(i.Feature.Score))).OrderByDescending(x => x.Score).Take(2).ToList();
        var second = ranked.Count > 1 ? ranked[1].Score : -1;
        var accepted = ranked[0].Score >= MinScore && ranked[0].Score - second >= MinMargin;
        return new UniqueMatch(col, row, w, h, accepted ? ranked[0].Icon : null, ranked[0].Score, second);
    }

    private static double Orange(PixelImage image, GridSpec grid, int col, int row, bool bottomRight)
    {
        var size = Math.Max(4, (int)Math.Round(grid.CellWidth * 0.23));
        var x0 = grid.Left - Math.Floor(grid.Left) + (bottomRight ? (col + 1) * grid.CellWidth - size - 1 : col * grid.CellWidth + 1);
        var y0 = grid.Top - Math.Floor(grid.Top) + (bottomRight ? (row + 1) * grid.CellHeight - size - 1 : row * grid.CellHeight + 1);
        int hits = 0, left = (int)Math.Round(x0), top = (int)Math.Round(y0);
        for (var y = Math.Max(0, top); y < Math.Min(image.Height, top + size); y++)
        for (var x = Math.Max(0, left); x < Math.Min(image.Width, left + size); x++)
        {
            var o = (y * image.Width + x) * 4;
            int b = image.Bgra[o], g = image.Bgra[o + 1], r = image.Bgra[o + 2];
            if (r > 80 && r > 1.4 * g && g > 1.15 * b && r - b > 50) hits++;
        }
        return hits / (double)(size * size);
    }
}
