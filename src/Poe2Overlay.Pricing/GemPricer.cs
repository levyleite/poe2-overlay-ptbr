using System.Text.Json;

namespace Poe2Overlay.Pricing;

/// <summary>
/// Prices of finished gems ("Skill: Rain of Blades"), which poe.ninja does not list: asked on the official trade site,
/// one gem at a time within its rate limit, and kept on disk for some hours. Never touches the game.
/// </summary>
public sealed class GemPricer
{
    private static readonly TimeSpan MaxAge = TimeSpan.FromHours(6);
    private static readonly TimeSpan MaxWait = TimeSpan.FromSeconds(65);

    private readonly TradeClient _trade;
    private readonly string _file;
    private readonly object _gate = new();
    private readonly SemaphoreSlim _oneAtATime = new(1);
    private readonly Dictionary<string, Entry> _known;

    /// <param name="Divine">Null = nobody is selling it.</param>
    public sealed record Entry(double? Divine, DateTimeOffset At);

    public GemPricer(TradeClient trade, string cacheFile)
    {
        _trade = trade;
        _file = cacheFile;
        _known = Load(cacheFile);
    }

    public bool TryGetKnown(string gem, string league, out double? divine)
    {
        lock (_gate)
        {
            var found = _known.TryGetValue(Key(gem, league), out var e) && DateTimeOffset.UtcNow - e.At < MaxAge;
            divine = found ? e!.Divine : null;
            return found;
        }
    }

    /// <summary>The known price, or one search on the trade site (waiting first if the site asked for a pause).</summary>
    /// <exception cref="TradeBusyException">The site wants a pause longer than is worth waiting for.</exception>
    public async Task<double?> GetAsync(string gem, PriceBook book, CancellationToken ct = default)
    {
        await _oneAtATime.WaitAsync(ct);
        try
        {
            if (TryGetKnown(gem, book.League, out var known)) return known;
            var wait = _trade.BlockedFor;
            if (wait > MaxWait) throw new TradeBusyException(_trade.Blocked ?? "O site de trade pediu uma pausa.");
            if (wait > TimeSpan.Zero) await Task.Delay(wait + TimeSpan.FromMilliseconds(300), ct);

            var price = (await _trade.EstimateGemAsync(gem, book.League, book, ct)).Typical;
            lock (_gate)
            {
                _known[Key(gem, book.League)] = new Entry(price, DateTimeOffset.UtcNow);
                Save();
            }
            return price;
        }
        finally { _oneAtATime.Release(); }
    }

    private static string Key(string gem, string league) => league + "|" + gem;

    private void Save()
    {
        try
        {
            Directory.CreateDirectory(Path.GetDirectoryName(_file)!);
            File.WriteAllText(_file, JsonSerializer.Serialize(_known));
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException) { } // only costs a new search next time
    }

    private static Dictionary<string, Entry> Load(string file)
    {
        try { return File.Exists(file) ? JsonSerializer.Deserialize<Dictionary<string, Entry>>(File.ReadAllText(file)) ?? [] : []; }
        catch (Exception ex) when (ex is IOException or JsonException or UnauthorizedAccessException) { return []; }
    }
}
