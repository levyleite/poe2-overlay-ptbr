using System.Runtime.InteropServices;
using Poe2Overlay.Core.Native;
using static Poe2Overlay.Core.Native.NativeMethods;

namespace Poe2Overlay.Core.Input;

public enum MouseSideButton { None = 0, XButton1 = 1, XButton2 = 2 }

public readonly record struct ScreenPoint(int X, int Y);

/// <summary>
/// Global low-level mouse hook. It only LISTENS: it reports side-button presses and cursor moves.
/// It never captures anything itself and never sends input; the handler of a manual button press does.
/// Runs on its own thread with a message loop, as WH_MOUSE_LL requires.
/// </summary>
public sealed class MouseHook : IDisposable
{
    private readonly LowLevelMouseProc _proc; // keep the delegate alive
    private Thread? _thread;
    private uint _threadId;
    private nint _hook;

    public MouseHook() => _proc = HookProc;

    /// <summary>Raised on the hook thread; handlers must return quickly (dispatch work elsewhere).</summary>
    public event Action<MouseSideButton, ScreenPoint>? SideButtonDown;

    /// <summary>Raised on the hook thread for every cursor move. Keep handlers trivial.</summary>
    public event Action<ScreenPoint>? Moved;

    /// <summary>Physical left/right click (listen only: the click always reaches the game).</summary>
    public event Action<ScreenPoint>? Clicked;

    /// <summary>When it returns true for a press, the press is not passed on to the game.</summary>
    public Func<MouseSideButton, bool>? ShouldSwallow { get; set; }

    public void Start()
    {
        if (_thread is not null) return;
        using var ready = new ManualResetEventSlim();
        Exception? failure = null;
        _thread = new Thread(() =>
        {
            _threadId = GetCurrentThreadId();
            _hook = SetWindowsHookEx(WH_MOUSE_LL, _proc, GetModuleHandle(null), 0);
            if (_hook == 0) failure = new InvalidOperationException($"SetWindowsHookEx falhou ({Marshal.GetLastWin32Error()}).");
            ready.Set();
            if (_hook == 0) return;
            while (GetMessage(out _, 0, 0, 0) > 0) { }
            UnhookWindowsHookEx(_hook);
            _hook = 0;
        }) { IsBackground = true, Name = "MouseHook" };
        _thread.Start();
        ready.Wait();
        if (failure is not null) { _thread = null; throw failure; }
    }

    private nint HookProc(int nCode, nint wParam, nint lParam)
    {
        if (nCode >= 0)
        {
            var data = Marshal.PtrToStructure<MSLLHOOKSTRUCT>(lParam);
            var msg = (int)wParam;
            var injected = (data.flags & LLMHF_INJECTED) != 0;
            if (msg == WM_MOUSEMOVE)
            {
                Moved?.Invoke(new ScreenPoint(data.pt.X, data.pt.Y));
            }
            else if (!injected && (msg == WM_LBUTTONDOWN || msg == WM_RBUTTONDOWN))
            {
                Clicked?.Invoke(new ScreenPoint(data.pt.X, data.pt.Y));
            }
            else if (!injected && (msg == WM_XBUTTONDOWN || msg == WM_XBUTTONUP))
            {
                var button = (data.mouseData >> 16) switch
                {
                    XBUTTON1 => MouseSideButton.XButton1,
                    XBUTTON2 => MouseSideButton.XButton2,
                    _ => MouseSideButton.None,
                };
                if (button != MouseSideButton.None)
                {
                    var swallow = ShouldSwallow?.Invoke(button) ?? false;
                    if (msg == WM_XBUTTONDOWN) SideButtonDown?.Invoke(button, new ScreenPoint(data.pt.X, data.pt.Y));
                    if (swallow) return 1;
                }
            }
        }
        return CallNextHookEx(_hook, nCode, wParam, lParam);
    }

    public void Dispose()
    {
        if (_thread is null) return;
        PostThreadMessage(_threadId, WM_QUIT, 0, 0);
        _thread.Join(1000);
        _thread = null;
    }
}
