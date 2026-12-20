using System.Text.RegularExpressions;

namespace Poe2Overlay.Pricing.Tests;

/// <summary>
/// ADR-002 ("modo conforme"), checked against the source tree: game interaction
/// (SendInput / clipboard capture / screen capture) may only be reached from a manual-press handler,
/// and no timer may live next to it.
/// </summary>
public class ComplianceArchitectureTests
{
    private static string RepoRoot()
    {
        var dir = new DirectoryInfo(AppContext.BaseDirectory);
        while (dir is not null && !File.Exists(Path.Combine(dir.FullName, "Poe2Overlay.sln"))) dir = dir.Parent;
        return dir?.FullName ?? throw new DirectoryNotFoundException("Poe2Overlay.sln não encontrado.");
    }

    private static IEnumerable<(string Rel, string Text)> SourceFiles() =>
        Directory.EnumerateFiles(Path.Combine(RepoRoot(), "src"), "*.cs", SearchOption.AllDirectories)
            .Where(p => !p.Contains($"{Path.DirectorySeparatorChar}obj{Path.DirectorySeparatorChar}") && !p.Contains($"{Path.DirectorySeparatorChar}bin{Path.DirectorySeparatorChar}"))
            .Select(p => (Path.GetRelativePath(RepoRoot(), p).Replace('\\', '/'), File.ReadAllText(p)));

    /// <summary>Files allowed to start a capture. Add a file here only with a manual key press as its trigger.</summary>
    private static readonly string[] CaptureCallers =
    [
        "src/Poe2Overlay.App/HotkeyRouter.cs",
        "src/Poe2Overlay.Core/Capture/ClipboardCapture.cs",
        "src/Poe2Overlay.Core/Capture/ScreenCapture.cs",
    ];

    [Fact]
    public void Only_hotkey_router_starts_a_capture()
    {
        var offenders = SourceFiles()
            .Where(f => Regex.IsMatch(f.Text, @"\bCaptureOnce\s*\(|\bSendInput\s*\(") && !CaptureCallers.Contains(f.Rel))
            .Where(f => !f.Rel.EndsWith("Native/NativeMethods.cs"))
            .Select(f => f.Rel)
            .ToList();
        Assert.True(offenders.Count == 0, "Captura/SendInput fora do handler de tecla: " + string.Join(", ", offenders));
    }

    [Fact]
    public void No_timers_in_capture_code()
    {
        var timer = new Regex(@"\b(DispatcherTimer|System\.Threading\.Timer|System\.Timers\.Timer|PeriodicTimer|FileSystemWatcher)\b|new\s+Timer\s*\(");
        var offenders = SourceFiles()
            .Where(f => f.Rel.Contains("/Capture/") || f.Rel.Contains("/Input/") || f.Rel.EndsWith("HotkeyRouter.cs") || f.Rel.Contains("/Poe2Overlay.Vision/"))
            .Where(f => timer.IsMatch(f.Text))
            .Select(f => f.Rel)
            .ToList();
        Assert.True(offenders.Count == 0, "Timer/watcher no caminho de captura: " + string.Join(", ", offenders));
    }

    [Fact]
    public void Mouse_hook_ignores_injected_input()
    {
        // Our own SendInput must never be able to re-trigger a capture.
        var hook = SourceFiles().Single(f => f.Rel.EndsWith("Core/Input/MouseHook.cs")).Text;
        Assert.Contains("LLMHF_INJECTED", hook);
    }
}
