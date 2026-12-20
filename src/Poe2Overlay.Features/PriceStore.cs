using Poe2Overlay.Pricing;

namespace Poe2Overlay.Features;

/// <summary>
/// Holds the current <see cref="PriceBook"/>. Source order: our Supabase (filled hourly from poe.ninja),
/// then poe.ninja directly as a fallback. Web APIs only; never reads the game.
/// </summary>
public sealed class PriceStore : IDisposable
{
    private readonly AppSettings _settings;
    private readonly HttpClient _ninjaHttp;
    private readonly HttpClient? _supabaseHttp;
    private readonly PoeNinjaClient _ninja;
    private readonly SupabasePriceSource? _supabase;
    private readonly SemaphoreSlim _gate = new(1, 1);
    private volatile PriceBook? _book;

    public PriceStore(AppSettings settings, string? cacheDirectory = null)
    {
        _settings = settings;
        var cacheDir = cacheDirectory ?? Path.Combine(AppSettings.AppDataDirectory, "cache");
        _ninjaHttp = PoeNinjaClient.CreateHttpClient(settings.UserAgent);
        _ninja = new PoeNinjaClient(new HttpDiskCache(_ninjaHttp, Path.Combine(cacheDir, "ninja")));

        if (settings.UseSupabase)
        {
            _supabaseHttp = SupabasePriceSource.CreateHttpClient(settings.UserAgent, settings.SupabaseKey);
            _supabase = new SupabasePriceSource(new HttpDiskCache(_supabaseHttp, Path.Combine(cacheDir, "supabase")), settings.SupabaseUrl);
        }
    }

    public PriceBook? Current => _book;

    public PoeNinjaClient Ninja => _ninja;

    /// <summary>"supabase" or "poe.ninja": where the current book came from.</summary>
    public string? Source { get; private set; }

    public async Task<PriceBook> RefreshAsync(IProgress<string>? progress = null, CancellationToken ct = default)
    {
        await _gate.WaitAsync(ct);
        try
        {
            var maxAge = TimeSpan.FromMinutes(Math.Max(5, _settings.PriceCacheMinutes));
            var auto = string.IsNullOrWhiteSpace(_settings.League) || _settings.League.Equals("auto", StringComparison.OrdinalIgnoreCase);
            PriceBook book;

            if (_supabase is not null)
            {
                try
                {
                    var league = auto ? await _supabase.GetCurrentLeagueAsync(ct) : _settings.League.Trim();
                    progress?.Report($"Liga: {league} (Supabase)");
                    book = await _supabase.LoadPriceBookAsync(league, maxAge, ct);
                    Source = "supabase";
                    _book = book;
                    return book;
                }
                catch (Exception ex) when (!ct.IsCancellationRequested)
                {
                    progress?.Report($"aviso: Supabase indisponível ({ex.Message}); usando poe.ninja direto.");
                }
            }

            var ninjaLeague = auto ? await _ninja.GetCurrentLeagueAsync(ct) : _settings.League.Trim();
            progress?.Report($"Liga: {ninjaLeague} (poe.ninja)");
            book = await _ninja.LoadPriceBookAsync(ninjaLeague, maxAge, progress, ct);
            Source = "poe.ninja";
            _book = book;
            return book;
        }
        finally { _gate.Release(); }
    }

    public void Dispose()
    {
        _ninjaHttp.Dispose();
        _supabaseHttp?.Dispose();
        _gate.Dispose();
    }
}
