using System.Runtime.InteropServices;
using static Poe2Overlay.Core.Native.NativeMethods;

namespace Poe2Overlay.Core.Input;

/// <summary>
/// Global low-level keyboard hook that only LISTENS: it reports key presses (e.g. Esc / I to hide our overlay)
/// and always passes them on to the game unchanged. It never sends input and never captures anything.
/// </summary>
public sealed class KeyboardHook : IDisposable
{
    private const int WH_KEYBOARD_LL = 13;
    private const int WM_KEYDOWN = 0x0100, WM_SYSKEYDOWN = 0x0104;
    private const uint LLKHF_INJECTED = 0x10;

    private readonly LowLevelMouseProc _proc; // same signature as the mouse hook procedure
    private Thread? _thread;
    private uint _threadId;
    private nint _hook;

    public KeyboardHook() => _proc = HookProc;

    /// <summary>Raised on the hook thread with the virtual-key code; handlers must return quickly.</summary>
    public event Action<int>? KeyDown;

    [StructLayout(LayoutKind.Sequential)]
    private struct KBDLLHOOKSTRUCT
    {
        public uint vkCode, scanCode, flags, time;
        public nint dwExtraInfo;
    }

    public void Start()
    {
        if (_thread is not null) return;
        using var ready = new ManualResetEventSlim();
        Exception? failure = null;
        _thread = new Thread(() =>
        {
            _threadId = GetCurrentThreadId();
            _hook = SetWindowsHookEx(WH_KEYBOARD_LL, _proc, GetModuleHandle(null), 0);
            if (_hook == 0) failure = new InvalidOperationException($"SetWindowsHookEx (teclado) falhou ({Marshal.GetLastWin32Error()}).");
            ready.Set();
            if (_hook == 0) return;
            while (GetMessage(out _, 0, 0, 0) > 0) { }
            UnhookWindowsHookEx(_hook);
            _hook = 0;
        }) { IsBackground = true, Name = "KeyboardHook" };
        _thread.Start();
        ready.Wait();
        if (failure is not null) { _thread = null; throw failure; }
    }

    private nint HookProc(int nCode, nint wParam, nint lParam)
    {
        if (nCode >= 0 && ((int)wParam == WM_KEYDOWN || (int)wParam == WM_SYSKEYDOWN))
        {
            var data = Marshal.PtrToStructure<KBDLLHOOKSTRUCT>(lParam);
            if ((data.flags & LLKHF_INJECTED) == 0) KeyDown?.Invoke((int)data.vkCode);
        }
        return CallNextHookEx(_hook, nCode, wParam, lParam); // never swallow: the game gets every key
    }

    public void Dispose()
    {
        if (_thread is null) return;
        PostThreadMessage(_threadId, WM_QUIT, 0, 0);
        _thread.Join(1000);
        _thread = null;
    }

    /// <summary>"Escape", "I", "F5"… → virtual-key code.</summary>
    public static bool TryParseKey(string text, out int vk)
    {
        vk = 0;
        var t = text.Trim().ToUpperInvariant();
        switch (t)
        {
            case "ESC" or "ESCAPE": vk = 0x1B; return true;
            case "SPACE": vk = 0x20; return true;
            case "TAB": vk = 0x09; return true;
        }
        if (t.Length == 1 && char.IsAsciiLetterOrDigit(t[0])) { vk = t[0]; return true; }
        if (t.Length is 2 or 3 && t[0] == 'F' && int.TryParse(t[1..], out var f) && f is >= 1 and <= 24) { vk = 0x70 + f - 1; return true; }
        return false;
    }
}
