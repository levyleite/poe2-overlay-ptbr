using System.Diagnostics;
using System.Net.Http.Headers;
using System.Reflection;
using System.Text.Json;

namespace Poe2Overlay.App;

/// <summary>
/// Self-update from GitHub Releases: compares the latest release tag (vX.Y.Z) with this build, downloads the
/// Poe2Overlay.exe asset, swaps it in place (a running exe can be renamed, not overwritten) and restarts.
/// Only the published single-file build updates itself; a dev build (dotnet run) just logs.
/// </summary>
internal static class Updater
{
    public const string AssetName = "Poe2Overlay.exe";

    public static Version Current =>
        Assembly.GetEntryAssembly()?.GetName().Version is { } v ? new Version(v.Major, v.Minor, Math.Max(0, v.Build)) : new Version(0, 0, 0);

    /// <summary>Removes the previous exe left by the last update.</summary>
    public static void CleanupOld()
    {
        try
        {
            var exe = Environment.ProcessPath;
            if (exe is not null && File.Exists(exe + ".old")) File.Delete(exe + ".old");
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException) { }
    }

    public sealed record Release(Version Version, string Tag, string DownloadUrl, string Notes);

    public static async Task<Release?> CheckAsync(HttpClient http, string repo, CancellationToken ct = default)
    {
        using var req = new HttpRequestMessage(HttpMethod.Get, $"https://api.github.com/repos/{repo}/releases/latest");
        req.Headers.Accept.Add(new MediaTypeWithQualityHeaderValue("application/vnd.github+json"));
        using var res = await http.SendAsync(req, ct);
        if (!res.IsSuccessStatusCode) return null;
        using var doc = JsonDocument.Parse(await res.Content.ReadAsStringAsync(ct));
        var root = doc.RootElement;
        var tag = root.GetProperty("tag_name").GetString() ?? "";
        if (!Version.TryParse(tag.TrimStart('v', 'V'), out var version)) return null;
        foreach (var asset in root.GetProperty("assets").EnumerateArray())
            if (string.Equals(asset.GetProperty("name").GetString(), AssetName, StringComparison.OrdinalIgnoreCase))
                return new Release(version, tag, asset.GetProperty("browser_download_url").GetString()!,
                                   root.TryGetProperty("body", out var b) ? b.GetString() ?? "" : "");
        return null;
    }

    /// <summary>True when this process is the published single-file exe (the thing that can replace itself).</summary>
    public static bool CanSelfUpdate =>
        Environment.ProcessPath is { } p && Path.GetFileName(p).Equals(AssetName, StringComparison.OrdinalIgnoreCase)
        && !File.Exists(Path.Combine(Path.GetDirectoryName(p)!, "Poe2Overlay.dll"));

    /// <summary>Downloads the new exe next to the current one and swaps them. Returns the path to start.</summary>
    public static async Task<string> DownloadAndSwapAsync(HttpClient http, Release release, CancellationToken ct = default)
    {
        var exe = Environment.ProcessPath!;
        var tmp = exe + ".new";
        await using (var src = await http.GetStreamAsync(release.DownloadUrl, ct))
        await using (var dst = File.Create(tmp))
            await src.CopyToAsync(dst, ct);
        if (new FileInfo(tmp).Length < 1_000_000) { File.Delete(tmp); throw new IOException("download incompleto"); }

        if (File.Exists(exe + ".old")) File.Delete(exe + ".old");
        File.Move(exe, exe + ".old");
        try { File.Move(tmp, exe); }
        catch { File.Move(exe + ".old", exe); throw; }
        return exe;
    }

    public static void Restart(string exe) =>
        Process.Start(new ProcessStartInfo(exe, "--updated") { UseShellExecute = false, WorkingDirectory = Path.GetDirectoryName(exe)! });
}
