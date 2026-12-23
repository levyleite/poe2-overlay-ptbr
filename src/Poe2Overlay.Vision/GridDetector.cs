using Poe2Overlay.Core.Capture;

namespace Poe2Overlay.Vision;

/// <summary>
/// Tells whether an item grid is really on screen where we expect it, by looking for its thin border lines
/// in an image that was ALREADY captured. Used to know if the Ritual "Favours" window is the open panel.
/// </summary>
public static class GridDetector
{
    /// <summary>A real grid scores close to 1 (items hide a few lines); ordinary scenery stays far below.</summary>
    public const double OpenThreshold = 0.5;

    private const double MinContrast = 8;

    public static bool IsOpen(PixelImage gridImage, GridSpec grid) => LineScore(gridImage, grid) >= OpenThreshold;

    /// <summary>Fraction of the inner cell borders that show a line brighter than both of its sides.</summary>
    public static double LineScore(PixelImage image, GridSpec grid) => LineScore(image, grid, grid.Bounds);

    /// <param name="area">What the image shows, when it is larger than the grid.</param>
    public static double LineScore(PixelImage image, GridSpec grid, PixelRect area)
    {
        var offX = grid.Left - area.X;
        var offY = grid.Top - area.Y;
        var side = Math.Max(3, (int)Math.Round(grid.CellWidth * 0.08));
        int hits = 0, total = 0;

        for (var row = 0; row < grid.Rows; row++)
        for (var col = 1; col < grid.Columns; col++)
        {
            var x = (int)Math.Round(offX + col * grid.CellWidth);
            var from = (int)(offY + (row + 0.2) * grid.CellHeight);
            var to = (int)(offY + (row + 0.8) * grid.CellHeight);
            total++;
            if (HasLine(d => Average(image, x + d, x + d, from, to), side)) hits++;
        }
        for (var row = 1; row < grid.Rows; row++)
        for (var col = 0; col < grid.Columns; col++)
        {
            var y = (int)Math.Round(offY + row * grid.CellHeight);
            var from = (int)(offX + (col + 0.2) * grid.CellWidth);
            var to = (int)(offX + (col + 0.8) * grid.CellWidth);
            total++;
            if (HasLine(d => Average(image, from, to, y + d, y + d), side)) hits++;
        }
        return total == 0 ? 0 : hits / (double)total;
    }

    /// <summary>The line may be a pixel or two off because the cell size is fractional.</summary>
    private static bool HasLine(Func<int, double> at, int side)
    {
        var line = Enumerable.Range(-2, 5).Max(at);
        return line - at(-side) >= MinContrast && line - at(side) >= MinContrast;
    }

    private static double Average(PixelImage img, int x0, int x1, int y0, int y1)
    {
        x0 = Math.Clamp(x0, 0, img.Width - 1); x1 = Math.Clamp(x1, 0, img.Width - 1);
        y0 = Math.Clamp(y0, 0, img.Height - 1); y1 = Math.Clamp(y1, 0, img.Height - 1);
        double sum = 0;
        for (var y = y0; y <= y1; y++)
        for (var x = x0; x <= x1; x++)
        {
            var o = (y * img.Width + x) * 4;
            sum += 0.114 * img.Bgra[o] + 0.587 * img.Bgra[o + 1] + 0.299 * img.Bgra[o + 2];
        }
        return sum / ((x1 - x0 + 1) * (y1 - y0 + 1));
    }
}
