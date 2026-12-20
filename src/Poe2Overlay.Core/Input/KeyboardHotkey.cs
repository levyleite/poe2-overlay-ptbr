using static Poe2Overlay.Core.Native.NativeMethods;

namespace Poe2Overlay.Core.Input;

/// <summary>A RegisterHotKey binding such as "Alt+D" or "Ctrl+Shift+F5".</summary>
public sealed record KeyboardHotkey(uint Modifiers, uint VirtualKey, string Text)
{
    public const uint MOD_ALT = 0x1, MOD_CONTROL = 0x2, MOD_SHIFT = 0x4, MOD_NOREPEAT = 0x4000;
    public const int WmHotkey = WM_HOTKEY;

    public static bool TryParse(string? text, out KeyboardHotkey hotkey)
    {
        hotkey = null!;
        if (string.IsNullOrWhiteSpace(text)) return false;
        uint mods = 0;
        uint? vk = null;
        foreach (var raw in text.Split('+', StringSplitOptions.TrimEntries | StringSplitOptions.RemoveEmptyEntries))
        {
            var part = raw.ToUpperInvariant();
            switch (part)
            {
                case "CTRL" or "CONTROL": mods |= MOD_CONTROL; break;
                case "ALT": mods |= MOD_ALT; break;
                case "SHIFT": mods |= MOD_SHIFT; break;
                default:
                    if (part.Length == 1 && char.IsAsciiLetterOrDigit(part[0])) vk = part[0];
                    else if (part.Length is 2 or 3 && part[0] == 'F' && int.TryParse(part[1..], out var f) && f is >= 1 and <= 24) vk = (uint)(0x70 + f - 1);
                    else return false;
                    break;
            }
        }
        if (vk is null) return false;
        hotkey = new KeyboardHotkey(mods | MOD_NOREPEAT, vk.Value, text.Trim());
        return true;
    }

    public bool Register(nint hwnd, int id) => RegisterHotKey(hwnd, id, Modifiers, VirtualKey);

    public static void Unregister(nint hwnd, int id) => UnregisterHotKey(hwnd, id);
}
