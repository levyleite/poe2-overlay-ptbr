using System.Security.Cryptography;
using System.Text;
using Poe2Overlay.Domain.Translation;
using Poe2Overlay.Pricing;

namespace Poe2Overlay.Vision;

/// <param name="Ambiguous">Several items share this icon (e.g. Exalted / Greater / Perfect): the cheapest is used.</param>
/// <param name="Tiers">For Exalted / Greater / Perfect style groups: item by the number of "I" strokes painted on the cell.</param>
public sealed record IconCandidate(string RefName, string LocalName, string IconUrl, bool Ambiguous, IconFeature Feature,
                                   IReadOnlyDictionary<int, (string RefName, string LocalName)>? Tiers = null);

/// <summary>
/// Icons of the 1×1 items, downloaded once from the official CDN
/// (URLs come from Exiled Exchange 2's items.ndjson) and cached on disk.
/// </summary>
public sealed class IconLibrary
{
    private IconLibrary(IReadOnlyList<IconCandidate> candidates) => Candidates = candidates;

    public IReadOnlyList<IconCandidate> Candidates { get; }

    public static async Task<IconLibrary> LoadAsync(
        ItemNameIndex index, PriceBook book, HttpClient http, string cacheDirectory,
        IProgress<string>? progress = null, CancellationToken ct = default)
    {
        Directory.CreateDirectory(cacheDirectory);

        // One candidate per icon URL; when several priced items share it, keep the cheapest (never overstate value).
        var groups = index.Entries
            .Where(e => e.Namespace == ItemNameIndex.NsItem && e.Width == 1 && e.Height == 1 && e.Icon is not null && !IsDuplicate(e.RefName))
            .Select(e => (Entry: e, Ok: book.TryGetStackable(e.RefName, out var p), Price: p))
            .GroupBy(x => x.Entry.Icon!)
            // Items without a price take part too, so that they are recognized as such instead of taking the price of a
            // look-alike. When an icon is shared, only its priced items count.
            .SelectMany(g => (g.Any(x => x.Ok) ? g.Where(x => x.Ok) : g).GroupBy(x => x.Entry.Icon!))
            .ToList();

        var candidates = new List<IconCandidate>(groups.Count);
        var downloaded = 0;
        using var gate = new SemaphoreSlim(4);
        var tasks = groups.Select(async g =>
        {
            var pick = g.OrderBy(x => x.Ok ? x.Price!.DivineValue : 0).First();
            var distinctNames = g.Select(x => x.Entry.RefName).Distinct().Count();
            var path = Path.Combine(cacheDirectory, Hash(g.Key) + ".png");
            await gate.WaitAsync(ct);
            try
            {
                if (!File.Exists(path))
                {
                    var bytes = await http.GetByteArrayAsync(g.Key, ct);
                    await File.WriteAllBytesAsync(path, bytes, ct);
                    Interlocked.Increment(ref downloaded);
                }
                var icon = await ImageCodec.LoadAsync(path);
                return new IconCandidate(pick.Entry.RefName, pick.Entry.Name, g.Key, distinctNames > 1, IconFeature.FromIcon(icon),
                                         TiersOf(g.Select(x => (x.Entry.RefName, x.Entry.Name))));
            }
            catch (Exception ex) when (ex is HttpRequestException or IOException or TaskCanceledException && !ct.IsCancellationRequested
                                       || ex is System.Runtime.InteropServices.COMException)
            {
                progress?.Report($"aviso: ícone de {pick.Entry.RefName}: {ex.Message}");
                return null;
            }
            finally { gate.Release(); }
        });

        foreach (var c in await Task.WhenAll(tasks))
            if (c is not null) candidates.Add(c);
        progress?.Report($"ícones: {candidates.Count} ({downloaded} baixados agora)");
        return new IconLibrary(candidates);
    }

    /// <summary>Entries that are not real drops but look exactly like a priced item (they would tie with it).</summary>
    private static bool IsDuplicate(string refName) =>
        refName.StartsWith("[DNT", StringComparison.Ordinal) || refName is "Uncut Skill Gem" or "Uncut Support Gem" or "Uncut Spirit Gem";

    /// <summary>"X", "Greater X", "Perfect X" (and "Lesser X") sharing one icon → strokes 0 / 2 / 3 (/ 1).</summary>
    internal static IReadOnlyDictionary<int, (string, string)>? TiersOf(IEnumerable<(string RefName, string LocalName)> items)
    {
        var list = items.DistinctBy(i => i.RefName).ToList();
        if (list.Count < 2) return null;
        var map = new Dictionary<int, (string, string)>();

        // uncut gems: "Uncut Skill Gem (Level 20)" ... the level is painted as a numeral ("XX")
        var levels = list.Select(i => (Item: i, M: System.Text.RegularExpressions.Regex.Match(i.RefName, @"\(Level (\d+)\)$"))).ToList();
        if (levels.All(l => l.M.Success))
        {
            foreach (var l in levels) map.TryAdd(int.Parse(l.M.Groups[1].Value), l.Item);
            return map;
        }

        foreach (var it in list)
        {
            var tier = it.RefName.StartsWith("Greater ", StringComparison.Ordinal) ? 2
                     : it.RefName.StartsWith("Perfect ", StringComparison.Ordinal) ? 3
                     : it.RefName.StartsWith("Lesser ", StringComparison.Ordinal) ? 1
                     : 0;
            if (!map.TryAdd(tier, it)) return null; // two plain names share an icon: not a tier family
        }
        return map.ContainsKey(0) || map.Count >= 2 ? map : null;
    }

    /// <summary>For tests: a library from already-built candidates.</summary>
    internal static IconLibrary FromCandidates(IReadOnlyList<IconCandidate> candidates) => new(candidates);

    /// <summary>Where the icon of <paramref name="url"/> is (or will be) cached.</summary>
    public static string CachePath(string cacheDirectory, string url) => Path.Combine(cacheDirectory, Hash(url) + ".png");

    private static string Hash(string url) => Convert.ToHexString(SHA256.HashData(Encoding.UTF8.GetBytes(url)))[..24];
}
