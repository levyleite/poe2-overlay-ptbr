using Poe2Overlay.Core.Capture;

namespace Poe2Overlay.Vision;

/// <summary>A grid of equal cells on screen, in physical pixels. Inventory = 12×5, normal stash tab = 12×12.</summary>
public sealed record GridSpec(double Left, double Top, double CellWidth, double CellHeight, int Columns, int Rows)
{
    /// <summary>Cells at arbitrary places (special stash tabs), as columns of a single row; null for a regular grid.</summary>
    private IReadOnlyList<PixelRect>? Slots { get; init; }
    private PixelRect? SlotArea { get; init; }

    public static GridSpec FromSlots(PixelRect area, IReadOnlyList<PixelRect> slots) =>
        new(area.X, area.Y, slots[0].Width, slots[0].Height, slots.Count, 1) { Slots = slots, SlotArea = area };

    public bool IsRegular => Slots is null;

    public PixelRect Bounds => SlotArea ?? new((int)Math.Floor(Left), (int)Math.Floor(Top),
        (int)Math.Ceiling(CellWidth * Columns), (int)Math.Ceiling(CellHeight * Rows));

    /// <summary>Cell rectangle relative to <see cref="Bounds"/> (i.e. inside the captured image).</summary>
    public PixelRect CellInImage(int col, int row)
    {
        if (Slots is not null)
        {
            var s = Slots[col].RelativeTo(Bounds);
            var i = Math.Max(1, (int)Math.Round(s.Width * 0.04));
            return new PixelRect(s.X + i, s.Y + i, s.Width - 2 * i, s.Height - 2 * i);
        }
        var x0 = Left + col * CellWidth - Math.Floor(Left);
        var y0 = Top + row * CellHeight - Math.Floor(Top);
        // a small inset avoids the cell border lines
        var inset = Math.Max(1, CellWidth * 0.04);
        return new PixelRect((int)Math.Round(x0 + inset), (int)Math.Round(y0 + inset),
            (int)Math.Round(CellWidth - 2 * inset), (int)Math.Round(CellHeight - 2 * inset));
    }

    /// <summary>Screen rectangle of an item that covers several cells (for drawing the label on top of it).</summary>
    public PixelRect CellOnScreen(int col, int row, int width, int height) =>
        CellOnScreen(col, row).Union(CellOnScreen(col + width - 1, row + height - 1));

    /// <summary>Screen rectangle of one cell.</summary>
    public PixelRect CellOnScreen(int col, int row) => Slots is not null ? Slots[col] :
        new((int)Math.Round(Left + col * CellWidth), (int)Math.Round(Top + row * CellHeight), (int)Math.Round(CellWidth), (int)Math.Round(CellHeight));

    /// <summary>The Ritual "Favours" window, measured at 1920×1080; the game UI scales with the screen height.</summary>
    public static GridSpec RitualFavours(int screenX, int screenY, int screenHeight)
    {
        var k = screenHeight / 1080.0;
        return new GridSpec(screenX + 306.6 * k, screenY + 266.3 * k, 52.62 * k, 52.7 * k, 12, 10);
    }

    /// <summary>The "War Spoils" window ("Take 1 item"), measured at 1920×1080.</summary>
    public static GridSpec WarSpoils(int screenX, int screenY, int screenHeight)
    {
        var k = screenHeight / 1080.0;
        return new GridSpec(screenX + 415.4 * k, screenY + 337.6 * k, 52.6 * k, 52.7 * k, 8, 5);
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

    /// <summary>The two closest icons, accepted or not (tuning only).</summary>
    public string Closest { get; init; } = "";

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
    /// Acceptance: the lower the score, the larger the lead over the runner-up must be. Tuned on real 1080p inventories
    /// after fine alignment: right icons score 0.80+ (look-alike runes 0.94+ with a lead of 0.02+), equipment parts up to 0.75.
    /// </summary>
    public double SureScore { get; init; } = 0.90;
    public double SureMargin { get; init; } = 0.02;
    public double StrongScore { get; init; } = 0.78;
    public double MinMargin { get; init; } = 0.08;

    /// <summary>A big numeral ("XVIII") covers part of the icon: a low score is still accepted with a huge lead.</summary>
    public double CoveredScore { get; init; } = 0.62;
    public double CoveredMargin { get; init; } = 0.20;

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

            var samples = CropScales.Select(k => k >= 0.999 ? full : IconFeature.Sample(gridImage.Crop(Centered(cellRect, k)))).ToArray();
            var finalists = library.Candidates.Select(c => (Icon: c, Score: samples.Max(c.Feature.Score)))
                                              .OrderByDescending(x => x.Score).Take(Finalists).ToList();
            // a one-pixel shift matters for look-alike icons (runes): align the finalists precisely before comparing them
            var aligned = finalists.Count > 0 && finalists[0].Score >= WorthAligning ? AlignedSamples(gridImage, cellRect) : samples;
            var ranked = finalists.Select(x => (x.Icon, Score: Math.Max(x.Score, aligned.Max(x.Icon.Feature.Score))))
                                  .OrderByDescending(x => x.Score).ToList();
            var best = ranked.Count > 0 ? ranked[0].Icon : null;
            var bestScore = ranked.Count > 0 ? ranked[0].Score : -1;
            var second = ranked.Count > 1 ? ranked[1].Score : -1;
            var margin = bestScore - second;
            var accepted = best is not null &&
                           (bestScore >= SureScore && margin >= SureMargin || bestScore >= StrongScore && margin >= MinMargin
                             || bestScore >= CoveredScore && margin >= CoveredMargin);
            var match = new CellMatch(col, row, false, accepted ? best : null, bestScore, second)
            {
                Closest = string.Join(" | ", ranked.Take(3).Select(x => $"{x.Icon.RefName} {x.Score:0.000}")),
            };
            if (match.Item?.Tiers is not null) match.Numeral = TierNumeralReader.Read(gridImage.Crop(cellRect));
            result[i] = match;
        });
        return result;
    }

    /// <summary>
    /// Uniques of any size, and the 1×1 items in the cells they leave free. For windows where the game offers items to pick.
    /// </summary>
    public (IReadOnlyList<CellMatch> Cells, IReadOnlyList<UniqueMatch> Uniques) ScanWithUniques(
        PixelImage gridImage, GridSpec grid, IconLibrary library, UniqueLibrary? uniqueLibrary)
    {
        var uniques = UniqueFinder.Find(gridImage, grid, uniqueLibrary);
        var cells = Scan(gridImage, grid, library).Where(c => !uniques.Any(u => u.Covers(c.Column, c.Row))).ToList();
        return (cells, uniques);
    }

    private const int Finalists = 12;
    private const double WorthAligning = 0.40;

    private static IReadOnlyList<CellSample> AlignedSamples(PixelImage image, PixelRect cell)
    {
        var list = new List<CellSample>();
        foreach (var scale in (double[])[1.04, 1.0, 0.96, 0.92, 0.88])
        {
            var r = Centered(cell, scale);
            for (var dy = -2; dy <= 2; dy++)
            for (var dx = -2; dx <= 2; dx++)
                list.Add(IconFeature.Sample(image.Crop(new PixelRect(Math.Max(0, r.X + dx), Math.Max(0, r.Y + dy), r.Width, r.Height))));
        }
        return list;
    }

    private static PixelRect Centered(PixelRect r, double scale)
    {
        var w = (int)Math.Round(r.Width * scale);
        var h = (int)Math.Round(r.Height * scale);
        return new PixelRect(r.X + (r.Width - w) / 2, r.Y + (r.Height - h) / 2, w, h);
    }
}
