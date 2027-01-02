using System.Text.Json;
using System.Text.Json.Serialization;

namespace Poe2Overlay.Features;

public sealed class GridSettings
{
    public double Left { get; set; }
    public double Top { get; set; }
    public double CellWidth { get; set; }
    public double CellHeight { get; set; }
    public int Columns { get; set; } = 12;
    public int Rows { get; set; } = 5;
}

public sealed class RegionSettings
{
    public int X { get; set; }
    public int Y { get; set; }
    public int Width { get; set; }
    public int Height { get; set; }
}

/// <summary>User settings, stored as JSON in %APPDATA%\Poe2OverlayPtBr\settings.json.</summary>
public sealed class AppSettings
{
    public const string Disclaimer = "This product isn't affiliated with or endorsed by Grinding Gear Games in any way.";

    /// <summary>"auto" = first league from poe.ninja (the current challenge league), or an exact league id.</summary>
    public string League { get; set; } = "auto";

    /// <summary>Price-check mouse button: XButton1, XButton2 or None.</summary>
    public string MouseButton { get; set; } = "XButton1";

    /// <summary>Do not pass the price-check mouse button on to the game while it is focused.</summary>
    public bool SwallowMouseButton { get; set; } = true;

    /// <summary>Optional keyboard hotkey for the price check, e.g. "Alt+D". Empty = none.</summary>
    public string KeyboardHotkey { get; set; } = "Ctrl+D";

    /// <summary>Inventory mode: one press = one screenshot of the inventory grid = a price on every recognized cell.</summary>
    public string InventoryHotkey { get; set; } = "Ctrl+Shift+D";

    /// <summary>Inventory grid on screen (physical pixels). Null until calibrated (tray → "Calibrar inventário").</summary>
    public GridSettings? InventoryGrid { get; set; }

    public double InventoryOverlaySeconds { get; set; } = 20;

    /// <summary>
    /// Rewards mode: one press = one screenshot of the open panel (Expedition Runeshape or Ritual Favours) = a price on
    /// each reward.
    /// </summary>
    public string ExpeditionHotkey { get; set; } = "Ctrl+Shift+E";

    /// <summary>Copies a stash search text that highlights good / dangerous waystones and tablets; each press gives the next one.</summary>
    public string BulkFilterHotkey { get; set; } = "Ctrl+G";

    /// <summary>Runeshape reward list on screen (physical px). Null = derived from the screen height (measured at 1080p).</summary>
    public RegionSettings? ExpeditionRegion { get; set; }

    /// <summary>Ritual "Favours" grid on screen (physical px). Null = derived from the screen height (measured at 1080p).</summary>
    public GridSettings? RitualGrid { get; set; }

    /// <summary>Keys that hide the inventory prices (and the item tooltip). They still reach the game.</summary>
    public List<string> OverlayCloseKeys { get; set; } = ["Escape", "I"];

    /// <summary>Save each inventory screenshot and its result to %APPDATA%\Poe2OverlayPtBr\scans (to tune recognition).</summary>
    public bool SaveScans { get; set; } = false;

    /// <summary>Ctrl+Alt+C (advanced copy, with tiers and ranges) instead of Ctrl+C.</summary>
    /// <summary>
    /// Copy with Ctrl+Alt+C (adds mod tiers) instead of Ctrl+C. Off by default: in PoE2 the Alt pins the item tooltip
    /// on screen. Plain Ctrl+C already has everything the price needs. (Replaces the old "AdvancedCopy" key.)
    /// </summary>
    public bool CopyWithAlt { get; set; } = false;

    public bool RestoreClipboard { get; set; } = true;

    /// <summary>Only react when the focused window is the game.</summary>
    public bool RequireGameForeground { get; set; } = true;

    public string GameWindowTitle { get; set; } = "Path of Exile 2";

    /// <summary>Read prices from our Supabase (filled hourly by the ninja-sync function). Falls back to poe.ninja.</summary>
    /// <summary>Checks GitHub Releases of this repo and updates itself (published exe only).</summary>
    public bool AutoUpdate { get; set; } = true;
    public string UpdateRepo { get; set; } = "levyleite/poe2-overlay-ptbr";

    public bool UseSupabase { get; set; } = true;

    public string SupabaseUrl { get; set; } = "https://ktzwaoenpcuzxknshrnp.supabase.co";

    /// <summary>Publishable key: public by design, it can only read the price tables (RLS).</summary>
    public string SupabaseKey { get; set; } = "sb_publishable_tsoGhvXdZqeds4V3ssjUiw_FOPCKIZ5";

    public int PriceCacheMinutes { get; set; } = 30;

    public double TooltipSeconds { get; set; } = 4;

    /// <summary>Hide the tooltip when the cursor moves this many pixels away from where it was shown.</summary>
    public int HideOnMoveDistance { get; set; } = 150;

    /// <summary>Save every captured clipboard text to %APPDATA%\Poe2OverlayPtBr\captures (test fixtures).</summary>
    public bool SaveCaptures { get; set; } = false;

    /// <summary>Optional contact appended to the User-Agent sent to poe.ninja (their API asks for one).</summary>
    public string UserAgentContact { get; set; } = "";

    [JsonIgnore]
    public string UserAgent => string.IsNullOrWhiteSpace(UserAgentContact)
        ? "poe2-overlay-ptbr/0.1"
        : $"poe2-overlay-ptbr/0.1 (contact: {UserAgentContact.Trim()})";

    public static string AppDataDirectory =>
        Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.ApplicationData), "Poe2OverlayPtBr");

    public static string DefaultPath => Path.Combine(AppDataDirectory, "settings.json");

    private static readonly JsonSerializerOptions Json = new() { WriteIndented = true, ReadCommentHandling = JsonCommentHandling.Skip, AllowTrailingCommas = true };

    /// <summary>Loads settings, writing the defaults first if the file does not exist.</summary>
    public static AppSettings LoadOrCreate(string? path = null)
    {
        path ??= DefaultPath;
        if (File.Exists(path))
        {
            var loaded = JsonSerializer.Deserialize<AppSettings>(File.ReadAllText(path), Json);
            if (loaded is not null) return loaded;
        }
        var settings = new AppSettings();
        settings.Save(path);
        return settings;
    }

    public void Save(string? path = null)
    {
        path ??= DefaultPath;
        Directory.CreateDirectory(Path.GetDirectoryName(path)!);
        File.WriteAllText(path, JsonSerializer.Serialize(this, Json));
    }
}
