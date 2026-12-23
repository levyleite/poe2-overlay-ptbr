using Poe2Overlay.Core.Capture;

namespace Poe2Overlay.Vision;

/// <summary>A grid of equal cells on screen, in physical pixels. Inventory = 12×5, normal stash tab = 12×12.</summary>
public sealed record GridSpec(double Left, double Top, double CellWidth, double CellHeight, int Columns, int Rows)
{
    public PixelRect Bounds => new((int)Math.Floor(Left), (int)Math.Floor(Top),
        (int)Math.Ceiling(CellWidth * Columns), (int)Math.Ceiling(CellHeight * Rows));

    /// <summary>Cell rectangle relative to <see cref="Bounds"/> (i.e. inside the captured image).</summary>
    public PixelRect CellInImage(int col, int row)
    {
        var x0 = Left + col * CellWidth - Math.Floor(Left);
        var y0 = Top + row * CellHeight - Math.Floor(Top);
        // a small inset avoids the cell border lines
        var inset = Math.Max(1, CellWidth * 0.04);
        return new PixelRect((int)Math.Round(x0 + inset), (int)Math.Round(y0 + inset),
            (int)Math.Round(CellWidth - 2 * inset), (int)Math.Round(CellHeight - 2 * inset));
    }

    /// <summary>Screen rectangle of a cell (for drawing the label on top of it).</summary>
    public PixelRect CellOnScreen(int col, int row) =>
        new((int)Math.Round(Left + col * CellWidth), (int)Math.Round(Top + row * CellHeight), (int)Math.Round(CellWidth), (int)Math.Round(CellHeight));

    /// <summary>The Ritual "Favours" window, measured at 1920×1080; the game UI scales with the screen height.</summary>
    public static GridSpec RitualFavours(int screenX, int screenY, int screenHeight)
    {
        var k = screenHeight / 1080.0;
        return new GridSpec(screenX + 306.6 * k, screenY + 266.3 * k, 52.62 * k, 52.7 * k, 12, 10);
    }

    /// <summary>From the centres of the top-left and bottom-right cells (calibration by pointing).</summary>
    public static GridSpec FromCellCenters(int x1, int y1, int x2, int y2, int columns, int rows)
    {
        var cw = (x2 - x1) / (double)(columns - 1);
        var ch = (y2 - y1) / (double)(rows - 1);
        return new GridSpec(x1 - cw / 2, y1 - ch / 2, cw, ch, columns, rows);
    }
}

public sealed record CellMatch(int Column, int Row, bool Empty, IconCandidate? Item, double Score, double SecondScore)
{
    public int StackSize { get; set; } = 1;

    /// <summary>Roman numeral painted on the cell ("II" = 2, "XX" = 20) when the icon is shared (tiers, gem levels).</summary>
    public int? Numeral { get; set; }

    /// <summary>The item after reading the tier numeral (falls back to the icon's cheapest item).</summary>
    public (string RefName, string LocalName, bool Ambiguous) Resolved
    {
        get
        {
            if (Item is null) return ("", "", false);
            if (Item.Tiers is { } tiers && Numeral is { } bars && bars >= 0)
            // (bars = numeral value; for currency 0 / 2 / 3)
            {
                // an unreadable or missing numeral means the plain item; never guess the expensive one
                if (tiers.TryGetValue(bars, out var t)) return (t.RefName, t.LocalName, false);
                if (bars <= 1 && tiers.TryGetValue(0, out var plain)) return (plain.RefName, plain.LocalName, false);
            }
            return (Item.RefName, Item.LocalName, Item.Ambiguous);
        }
    }
}

public sealed class InventoryScanner
{
    /// <summary>
    /// Acceptance: a strong match (score ≥ <see cref="StrongScore"/>) needs a lead of <see cref="MinMargin"/> over the
    /// runner-up; a weaker one (≥ <see cref="MinScore"/>) needs the larger <see cref="WeakMargin"/>. Tuned on a real 1080p inventory.
    /// </summary>
    public double StrongScore { get; init; } = 0.70;
    public double MinMargin { get; init; } = 0.08;
    public double MinScore { get; init; } = 0.62;
    public double WeakMargin { get; init; } = 0.14;

    /// <summary>A big numeral ("XVIII") covers part of the icon: a low score is still accepted with a huge lead.</summary>
    public double CoveredScore { get; init; } = 0.55;
    public double CoveredMargin { get; init; } = 0.22;

    /// <summary>The game draws icons a bit smaller than the cell; each cell is compared at these centred crop scales.</summary>
    public double[] CropScales { get; init; } = [1.0, 0.94, 0.88];

    /// <summary>Cells darker and flatter than this are treated as empty.</summary>
    public double EmptyMaxMean { get; init; } = 40;
    public double EmptyMaxStdDev { get; init; } = 14;

    public IReadOnlyList<CellMatch> Scan(PixelImage gridImage, GridSpec grid, IconLibrary library)
    {
        var result = new CellMatch[grid.Columns * grid.Rows];
        Parallel.For(0, result.Length, i =>
        {
            var col = i % grid.Columns;
            var row = i / grid.Columns;
            var cellRect = grid.CellInImage(col, row);
            var full = IconFeature.Sample(gridImage.Crop(cellRect));
            var (mean, std) = full.Luminance();
            if (mean < EmptyMaxMean && std < EmptyMaxStdDev)
            {
                result[i] = new CellMatch(col, row, true, null, 0, 0);
                return;
            }

            IconCandidate? best = null;
            double bestScore = -1, second = -1;
            var samples = CropScales.Select(k => k >= 0.999 ? full : IconFeature.Sample(gridImage.Crop(Centered(cellRect, k)))).ToArray();
            foreach (var c in library.Candidates)
            {
                var s = samples.Max(c.Feature.Score);
                if (s > bestScore) { second = bestScore; bestScore = s; best = c; }
                else if (s > second) second = s;
            }
            var margin = bestScore - second;
            var accepted = best is not null &&
                           (bestScore >= StrongScore && margin >= MinMargin || bestScore >= MinScore && margin >= WeakMargin
                             || bestScore >= CoveredScore && margin >= CoveredMargin);
            var match = new CellMatch(col, row, false, accepted ? best : null, bestScore, second);
            if (match.Item?.Tiers is not null) match.Numeral = TierNumeralReader.Read(gridImage.Crop(cellRect));
            result[i] = match;
        });
        return result;
    }

    private static PixelRect Centered(PixelRect r, double scale)
    {
        var w = (int)Math.Round(r.Width * scale);
        var h = (int)Math.Round(r.Height * scale);
        return new PixelRect(r.X + (r.Width - w) / 2, r.Y + (r.Height - h) / 2, w, h);
    }
}
