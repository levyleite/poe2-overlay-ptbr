using System.Diagnostics;
using System.Runtime.InteropServices;
using static Poe2Overlay.Core.Native.NativeMethods;

namespace Poe2Overlay.Core.Capture;

public sealed record ClipboardCaptureResult(string? Text, long ElapsedMs, string? Error);

/// <summary>
/// Compliant capture: for ONE manual key press, send ONE Ctrl+Alt+C (or Ctrl+C) to the game,
/// read the clipboard ONCE, then put the user's previous clipboard text back.
/// See docs/ADR-002-modo-conforme.md: only a hotkey handler may call <see cref="CaptureOnce"/>.
/// </summary>
public static class ClipboardCapture
{
    public static ClipboardCaptureResult CaptureOnce(bool advanced = true, int timeoutMs = 300, bool restorePrevious = true)
    {
        var sw = Stopwatch.StartNew();
        var previous = restorePrevious ? TryReadText() : null;
        var seqBefore = GetClipboardSequenceNumber();

        SendCopyChord(advanced);

        // Wait for the game to write the clipboard. This only watches the sequence number;
        // the clipboard content is read exactly once below.
        while (GetClipboardSequenceNumber() == seqBefore && sw.ElapsedMilliseconds < timeoutMs)
            Thread.Sleep(5);

        if (GetClipboardSequenceNumber() == seqBefore)
            return new ClipboardCaptureResult(null, sw.ElapsedMilliseconds, "O jogo não copiou nada (o cursor está sobre um item?).");

        var text = TryReadText();
        var elapsed = sw.ElapsedMilliseconds;
        if (restorePrevious && previous is not null) TryWriteText(previous);
        return new ClipboardCaptureResult(text, elapsed, text is null ? "Não consegui ler o clipboard." : null);
    }

    private static void SendCopyChord(bool advanced)
    {
        var keys = new List<INPUT> { Key(VK_CONTROL, false) };
        if (advanced) keys.Add(Key(VK_MENU, false));
        keys.Add(Key(VK_C, false));
        keys.Add(Key(VK_C, true));
        if (advanced) keys.Add(Key(VK_MENU, true));
        keys.Add(Key(VK_CONTROL, true));
        SendInput((uint)keys.Count, keys.ToArray(), Marshal.SizeOf<INPUT>());
    }

    private static INPUT Key(ushort vk, bool up) => new()
    {
        type = INPUT_KEYBOARD,
        U = new InputUnion { ki = new KEYBDINPUT { wVk = vk, dwFlags = up ? KEYEVENTF_KEYUP : 0 } },
    };

    private static bool OpenWithRetry()
    {
        for (var i = 0; i < 10; i++)
        {
            if (OpenClipboard(0)) return true;
            Thread.Sleep(10);
        }
        return false;
    }

    public static string? TryReadText()
    {
        if (!IsClipboardFormatAvailable(CF_UNICODETEXT) || !OpenWithRetry()) return null;
        try
        {
            var handle = GetClipboardData(CF_UNICODETEXT);
            if (handle == 0) return null;
            var ptr = GlobalLock(handle);
            if (ptr == 0) return null;
            try { return Marshal.PtrToStringUni(ptr); }
            finally { GlobalUnlock(handle); }
        }
        finally { CloseClipboard(); }
    }

    public static bool TryWriteText(string text)
    {
        if (!OpenWithRetry()) return false;
        try
        {
            EmptyClipboard();
            var bytes = (text.Length + 1) * 2;
            var hMem = GlobalAlloc(GMEM_MOVEABLE, (nuint)bytes);
            if (hMem == 0) return false;
            var ptr = GlobalLock(hMem);
            if (ptr == 0) { GlobalFree(hMem); return false; }
            try
            {
                Marshal.Copy(text.ToCharArray(), 0, ptr, text.Length);
                Marshal.WriteInt16(ptr, text.Length * 2, 0);
            }
            finally { GlobalUnlock(hMem); }
            if (SetClipboardData(CF_UNICODETEXT, hMem) == 0) { GlobalFree(hMem); return false; }
            return true; // the system owns hMem now
        }
        finally { CloseClipboard(); }
    }
}
