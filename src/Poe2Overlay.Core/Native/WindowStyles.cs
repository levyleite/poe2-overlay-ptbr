using static Poe2Overlay.Core.Native.NativeMethods;

namespace Poe2Overlay.Core.Native;

public static class WindowStyles
{
    /// <summary>Makes a window click-through, non-activating, topmost and hidden from Alt+Tab.</summary>
    public static void MakeOverlay(nint hwnd)
    {
        var ex = (long)GetWindowLongPtr(hwnd, GWL_EXSTYLE);
        ex |= WS_EX_LAYERED | WS_EX_TRANSPARENT | WS_EX_NOACTIVATE | WS_EX_TOOLWINDOW | WS_EX_TOPMOST;
        SetWindowLongPtr(hwnd, GWL_EXSTYLE, (nint)ex);
    }
}
