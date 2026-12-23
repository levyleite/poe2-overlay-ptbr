using Poe2Overlay.Core.Capture;

namespace Poe2Overlay.Vision;

/// <summary>
/// Finds the item cells of the open stash tab in an image that was ALREADY captured. Normal (12×12) and quad (24×24)
/// tabs are a regular grid. The special tabs (Currency, Ritual, Abyss...) each have their own layout, but every
/// occupied slot has the same dark-blue square background, so those are found by that instead of a map per tab.
/// </summary>
public static class StashLocator
{
    /// <summary>Screen area of the tab contents, measured at 1920×1080; the game UI scales with the screen height.</summary>
    public static PixelRect TabArea(int screenX, int screenY, int screenHeight)
    {
        var k = screenHeight / 1080.0;
        return new PixelRect(screenX + (int)(8 * k), screenY + (int)(120 * k), (int)Math.Ceiling(648 * k), (int)Math.Ceiling(690 * k));
    }

    /// <param name="image">Capture of exactly <paramref name="area"/> (see <see cref="TabArea"/>).</param>
    /// <returns>The cells in screen coordinates, or null when no stash tab with items is open.</returns>
    public static GridSpec? Locate(PixelImage image, PixelRect area)
    {
        var k = area.Width / 648.0;
        var cell = 52.67 * k;

        // tabs inside a folder sit lower: look for the grid lines over a range of heights
        var tries = new List<GridSpec>();
        for (var dy = -4; dy <= (int)(44 * k); dy++)
        for (var dx = -4; dx <= 4; dx++)
            tries.Add(new GridSpec(area.X + 9 * k + dx, area.Y + 6.5 * k + dy, cell, cell, 12, 12));
        var best = tries.AsParallel().Select(g => (Grid: g, Score: GridDetector.LineScore(image, g, area))).MaxBy(x => x.Score);
        if (best.Score >= GridDetector.OpenThreshold)
        {
            // a quad tab also has lines through the middle of every normal cell
            var middles = best.Grid with { Left = best.Grid.Left + cell / 2, Top = best.Grid.Top + cell / 2, Columns = 11, Rows = 11 };
            return GridDetector.LineScore(image, middles, area) >= GridDetector.OpenThreshold
                ? best.Grid with { CellWidth = cell / 2, CellHeight = cell / 2, Columns = 24, Rows = 24 }
                : best.Grid;
        }

        var slots = BlueSlots(image, cell).Select(s => s with { X = s.X + area.X, Y = s.Y + area.Y }).ToList();
        return slots.Count == 0 ? null : GridSpec.FromSlots(area, slots);
    }

    /// <summary>Square, cell-sized patches of the dark-blue background the game paints behind an item.</summary>
    internal static List<PixelRect> BlueSlots(PixelImage image, double cell)
    {
        int w = image.Width, h = image.Height;
        var blue = new bool[w * h];
        for (var i = 0; i < blue.Length; i++)
        {
            int b = image.Bgra[i * 4], max = Math.Max(image.Bgra[i * 4 + 1], image.Bgra[i * 4 + 2]);
            blue[i] = b >= 16 && b - max >= 11 && max < 48;
        }

        var seen = new bool[w * h];
        var patches = new List<PixelRect>();
        var queue = new Queue<int>();
        for (var start = 0; start < blue.Length; start++)
        {
            if (!blue[start] || seen[start]) continue;
            int x0 = w, x1 = 0, y0 = h, y1 = 0, size = 0;
            seen[start] = true;
            queue.Enqueue(start);
            while (queue.Count > 0)
            {
                var p = queue.Dequeue();
                size++;
                int x = p % w, y = p / w;
                x0 = Math.Min(x0, x); x1 = Math.Max(x1, x); y0 = Math.Min(y0, y); y1 = Math.Max(y1, y);
                if (x > 0) Visit(p - 1);
                if (x < w - 1) Visit(p + 1);
                if (y > 0) Visit(p - w);
                if (y < h - 1) Visit(p + w);
            }
            var r = new PixelRect(x0, y0, x1 - x0 + 1, y1 - y0 + 1);
            if (size >= cell * 0.5 && Fits(r)) patches.Add(r);
        }

        // a wide icon can cut the background in pieces: join those that together still fit in one slot
        for (var i = 0; i < patches.Count; i++)
        for (var j = i + 1; j < patches.Count; j++)
        {
            var u = patches[i].Union(patches[j]);
            if (!Fits(u)) continue;
            patches[i] = u;
            patches.RemoveAt(j);
            j = i; // the joined patch may now take others
        }

        return patches.Where(r => r.Width >= cell * 0.85 && r.Height >= cell * 0.85 && Math.Abs(r.Width - r.Height) <= cell * 0.12
                                  && EdgeCoverage(blue, w, r) >= 0.6)
                      .OrderBy(r => r.Y).ThenBy(r => r.X).ToList();

        bool Fits(PixelRect r) => r.Width <= cell * 1.1 && r.Height <= cell * 1.1;

        void Visit(int q)
        {
            if (!blue[q] || seen[q]) return;
            seen[q] = true;
            queue.Enqueue(q);
        }
    }

    /// <summary>Icons rarely reach the border of the slot: a real one is blue nearly all the way around.</summary>
    private static double EdgeCoverage(bool[] blue, int w, PixelRect r)
    {
        const int inset = 2;
        int hits = 0, total = 0;
        for (var x = r.X + inset; x < r.Right - inset; x++) { Count(x, r.Y + inset); Count(x, r.Bottom - 1 - inset); }
        for (var y = r.Y + inset; y < r.Bottom - inset; y++) { Count(r.X + inset, y); Count(r.Right - 1 - inset, y); }
        return hits / (double)total;

        void Count(int x, int y) { total++; if (blue[y * w + x]) hits++; }
    }
}
