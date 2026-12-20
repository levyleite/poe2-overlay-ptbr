using System.Text;
using static Poe2Overlay.Core.Native.NativeMethods;

namespace Poe2Overlay.Core.Capture;

public static class GameWindow
{
    public const string DefaultTitle = "Path of Exile 2";

    /// <summary>True when the focused window is the game (title match).</summary>
    public static bool IsForeground(string title = DefaultTitle)
    {
        var hwnd = GetForegroundWindow();
        if (hwnd == 0) return false;
        var sb = new StringBuilder(256);
        GetWindowText(hwnd, sb, sb.Capacity);
        return string.Equals(sb.ToString().Trim(), title, StringComparison.OrdinalIgnoreCase);
    }

    public static (int X, int Y) CursorPosition()
    {
        GetCursorPos(out var p);
        return (p.X, p.Y);
    }
}
