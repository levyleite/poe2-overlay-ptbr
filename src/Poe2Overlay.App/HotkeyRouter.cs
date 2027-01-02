using System.Windows.Threading;
using Poe2Overlay.Core.Capture;
using Poe2Overlay.Core.Input;
using Poe2Overlay.Domain.Items;
using Poe2Overlay.Features;
using Poe2Overlay.Features.PriceCheck;
using Poe2Overlay.Pricing;
using Poe2Overlay.Vision;

namespace Poe2Overlay.App;

/// <summary>
/// The only place that turns a MANUAL press into a game interaction (ADR-002):
/// one press → one Ctrl+C → one clipboard read → one tooltip, and
/// one press → one screenshot of the inventory grid → prices drawn on it. Nothing here runs on a timer.
/// </summary>
internal sealed class HotkeyRouter
{
    private readonly AppSettings _settings;
    private readonly PriceCheckService _priceCheck;
    private readonly PriceStore _prices;
    private readonly OverlayWindow _overlay;
    private readonly Dispatcher _ui;
    private readonly GridOverlayWindow _gridOverlay;
    private readonly ExpeditionOverlayWindow _expedition;
    private readonly Func<PixelRect> _expeditionRegion;
    private readonly GridOverlayWindow _ritualOverlay;
    private readonly Func<GridSpec> _ritualGrid;
    private readonly Func<GridSpec> _warSpoilsGrid;
    private readonly GridOverlayWindow _stashOverlay;
    private readonly Func<PixelRect> _stashArea;
    private RuneshapeReader? _runeshape;
    private readonly Func<IconLibrary?> _icons;
    private readonly Func<UniqueLibrary?> _uniques;
    private readonly Func<ItemIcons?> _itemIcons;
    private readonly HttpClient _http;
    private readonly TradeClient _trade;
    private readonly GemPricer _gems;
    private readonly IReadOnlyList<string> _gemNames;
    private CancellationTokenSource? _gemSearch;
    private readonly Action<string> _notify;
    private readonly InventoryScanner _scanner = new();
    private StackCountReader? _stackReader;
    private int _busy;
    private ScreenPoint? _calibrationFirst;

    public HotkeyRouter(AppSettings settings, PriceCheckService priceCheck, PriceStore prices, OverlayWindow overlay,
                        GridOverlayWindow gridOverlay, ExpeditionOverlayWindow expedition, Func<PixelRect> expeditionRegion,
                        GridOverlayWindow ritualOverlay, Func<GridSpec> ritualGrid, Func<GridSpec> warSpoilsGrid,
                        GridOverlayWindow stashOverlay, Func<PixelRect> stashArea,
                        Func<IconLibrary?> icons, Func<UniqueLibrary?> uniques, Func<ItemIcons?> itemIcons, IReadOnlyList<string> gemNames, HttpClient http,
                        Action<string> notify, Dispatcher ui)
    {
        _settings = settings;
        _priceCheck = priceCheck;
        _prices = prices;
        _overlay = overlay;
        _gridOverlay = gridOverlay;
        _expedition = expedition;
        _expeditionRegion = expeditionRegion;
        _ritualOverlay = ritualOverlay;
        _ritualGrid = ritualGrid;
        _warSpoilsGrid = warSpoilsGrid;
        _stashOverlay = stashOverlay;
        _stashArea = stashArea;
        _icons = icons;
        _uniques = uniques;
        _itemIcons = itemIcons;
        _http = http;
        _trade = new TradeClient(http);
        _gems = new GemPricer(_trade, Path.Combine(AppSettings.AppDataDirectory, "cache", "gems.json"));
        _gemNames = gemNames;
        _notify = notify;
        _ui = ui;
    }

    public bool IsCalibrating { get; private set; }

    /// <summary>Calibration only records where the cursor is on two presses; it captures nothing.</summary>
    public void StartCalibration()
    {
        IsCalibrating = true;
        _calibrationFirst = null;
        _notify($"Calibrar inventário: abra o inventário, ponha o mouse no CENTRO do quadradinho do canto superior esquerdo e aperte {_settings.InventoryHotkey}.");
    }

    /// <summary>Handler for the manual inventory press: toggle, calibrate, or scan once.</summary>
    public async void OnInventoryPressed(ScreenPoint cursor)
    {
        if (_gridOverlay.IsShowing || _stashOverlay.IsShowing) { _gridOverlay.HideOverlay(); _stashOverlay.HideOverlay(); return; }

        if (IsCalibrating || _settings.InventoryGrid is null)
        {
            if (!IsCalibrating) { StartCalibration(); return; }
            if (_calibrationFirst is null)
            {
                _calibrationFirst = cursor;
                _notify($"Agora o CENTRO do quadradinho do canto inferior direito, e aperte {_settings.InventoryHotkey} de novo.");
                return;
            }
            var a = _calibrationFirst.Value;
            var g = GridSpec.FromCellCenters(a.X, a.Y, cursor.X, cursor.Y, 12, 5);
            IsCalibrating = false;
            _calibrationFirst = null;
            if (g.CellWidth < 15 || g.CellHeight < 15 || Math.Abs(g.CellWidth / g.CellHeight - 1) > 0.25)
            {
                _notify("Calibração estranha (os quadrados não ficaram quadrados). Tente de novo pelo menu da bandeja.");
                return;
            }
            _settings.InventoryGrid = new GridSettings { Left = g.Left, Top = g.Top, CellWidth = g.CellWidth, CellHeight = g.CellHeight, Columns = 12, Rows = 5 };
            _settings.Save();
            Log.Info($"inventário calibrado: {g}");
            _notify($"Inventário calibrado (quadrado de {g.CellWidth:0.#} px). Aperte {_settings.InventoryHotkey} com o inventário aberto.");
            return;
        }

        if (_settings.RequireGameForeground && !GameWindow.IsForeground(_settings.GameWindowTitle)) return;
        var book = _prices.Current;
        var icons = _icons();
        if (book is null || icons is null) { _notify("Ainda carregando preços e ícones, tente em alguns segundos."); return; }
        if (Interlocked.Exchange(ref _busy, 1) == 1) return;
        try
        {
            var gs = _settings.InventoryGrid;
            var grid = new GridSpec(gs.Left, gs.Top, gs.CellWidth, gs.CellHeight, gs.Columns, gs.Rows);
            var sw = System.Diagnostics.Stopwatch.StartNew();
            var stashArea = _stashArea();
            var area = grid.Bounds.Union(stashArea);
            var shot = ScreenCapture.CaptureOnce(area); // the ONE screen read for this press
            var image = shot.Crop(grid.Bounds.RelativeTo(area));
            var captureMs = sw.ElapsedMilliseconds;
            var cells = await Task.Run(() => _scanner.Scan(image, grid, icons));
            _stackReader ??= new StackCountReader();
            await _stackReader.ReadAsync(image, grid, cells);
            var valuation = InventoryPricer.Price(cells, book);
            Log.Info($"inventário: {valuation.Labels.Count} itens, {valuation.Unrecognized} não reconhecidos, total {valuation.TotalText} " +
                     $"(captura {captureMs} ms, total {sw.ElapsedMilliseconds} ms)");
            _gridOverlay.ShowValuation(grid, valuation, TimeSpan.FromSeconds(Math.Max(3, _settings.InventoryOverlaySeconds)),
                book.ExaltedPerDivine, _itemIcons(), CloseHint(_settings.InventoryHotkey));
            if (_settings.SaveScans) _ = SaveScanAsync(image, cells, valuation);
            await PriceStashAsync(shot, area, stashArea, icons, book);
        }
        catch (Exception ex)
        {
            Log.Error("inventário", ex);
            _notify("Erro ao ler o inventário: " + ex.Message);
        }
        finally { Interlocked.Exchange(ref _busy, 0); }
    }

    /// <summary>The stash tab, if one is open, from the image already captured by <see cref="OnInventoryPressed"/>.</summary>
    private async Task PriceStashAsync(PixelImage shot, PixelRect area, PixelRect stashArea, IconLibrary icons, PriceBook book)
    {
        var sw = System.Diagnostics.Stopwatch.StartNew();
        var ritual = _ritualGrid();
        var (grid, image, cells) = await Task.Run(() =>
        {
            // the Ritual window overlaps the same place and has its own key
            if (GridDetector.IsOpen(shot.Crop(ritual.Bounds.RelativeTo(area)), ritual)) return default;
            var tab = shot.Crop(stashArea.RelativeTo(area));
            if (StashLocator.Locate(tab, stashArea) is not { } g) return default;
            var img = shot.Crop(g.Bounds.RelativeTo(area));
            return (g, img, _scanner.Scan(img, g, icons));
        });
        if (grid is null) return;
        await _stackReader!.ReadAsync(image, grid, cells);
        var valuation = InventoryPricer.Price(cells, book);
        Log.Info($"baú ({(grid.IsRegular ? $"{grid.Columns}×{grid.Rows}" : "aba especial")}): {valuation.Labels.Count} itens, " +
                 $"{valuation.Unrecognized} sem preço, total {valuation.TotalText} ({sw.ElapsedMilliseconds} ms)");
        // nothing we can price: not a stash tab, or one we cannot read (quad); a "total 0" would mislead
        if (valuation.Labels.Count == 0) return;
        _stashOverlay.ShowValuation(grid, valuation, TimeSpan.FromSeconds(Math.Max(3, _settings.InventoryOverlaySeconds)),
            book.ExaltedPerDivine, _itemIcons(), CloseHint(_settings.InventoryHotkey), "Baú", headerBelow: true);
        if (_settings.SaveScans) _ = SaveScanAsync(image, cells, valuation, "bau-");
    }

    private string CloseHint(string hotkey) => string.Join(" / ", new[] { hotkey }.Concat(
        _settings.OverlayCloseKeys.Select(k => k.Equals("Escape", StringComparison.OrdinalIgnoreCase) ? "Esc" : k)));

    /// <summary>
    /// Handler for the manual rewards press: one screenshot covering all the panels → a price per reward of the one that
    /// is open (Ritual Favours or War Spoils if its grid is there, otherwise the Expedition Runeshape list).
    /// </summary>
    public async void OnExpeditionPressed()
    {
        if (_ritualOverlay.IsShowing) { _ritualOverlay.HideOverlay(); return; }
        if (_expedition.IsShowing) { _expedition.HideOverlay(); return; }
        if (_settings.RequireGameForeground && !GameWindow.IsForeground(_settings.GameWindowTitle)) return;
        var book = _prices.Current;
        if (book is null) { _notify("Ainda carregando preços, tente em alguns segundos."); return; }
        if (Interlocked.Exchange(ref _busy, 1) == 1) return;
        try
        {
            var region = _expeditionRegion();
            var sw = System.Diagnostics.Stopwatch.StartNew();
            var windows = new[] { (Title: "Ritual", Grid: _ritualGrid()), (Title: "War Spoils", Grid: _warSpoilsGrid()) };
            var area = windows.Aggregate(region, (r, w) => r.Union(w.Grid.Bounds));
            var shot = ScreenCapture.CaptureOnce(area); // the ONE screen read for this press
            foreach (var (title, grid) in windows)
            {
                var gridImage = shot.Crop(grid.Bounds.RelativeTo(area));
                if (!GridDetector.IsOpen(gridImage, grid)) continue;
                await PriceRewardGridAsync(gridImage, grid, title, book, sw);
                return;
            }
            var image = shot.Crop(region.RelativeTo(area));
            _runeshape ??= new RuneshapeReader();
            var lines = (await _runeshape.ReadAsync(image, book, _gemNames)).ToList();
            FillKnownGems(lines, book.League);
            Log.Info($"expedition: {lines.Count} linhas, melhor {lines.FirstOrDefault(l => l.IsBest)?.Name ?? "-"} ({sw.ElapsedMilliseconds} ms)");
            _gemSearch?.Cancel();
            _gemSearch = new CancellationTokenSource();
            var searching = lines.Where(l => l.IsGem && !_gems.TryGetKnown(l.Name!, book.League, out _)).Select(l => l.Name!).ToHashSet();
            _expedition.ShowLines(region, lines, book.ExaltedPerDivine, _itemIcons(), RewardsDuration, searching);
            if (searching.Count > 0) _ = PriceGemsAsync(region, lines, searching, book, _gemSearch.Token);
            if (_settings.SaveScans) _ = SaveExpeditionAsync(image, lines);
        }
        catch (Exception ex)
        {
            Log.Error("recompensas", ex);
            _notify("Erro ao ler o painel de recompensas: " + ex.Message);
        }
        finally { Interlocked.Exchange(ref _busy, 0); }
    }

    private TimeSpan RewardsDuration => TimeSpan.FromSeconds(Math.Max(3, _settings.InventoryOverlaySeconds));

    private void FillKnownGems(List<RuneshapeLine> lines, string league)
    {
        for (var i = 0; i < lines.Count; i++)
            if (lines[i].IsGem && _gems.TryGetKnown(lines[i].Name!, league, out var p))
                lines[i] = lines[i] with { UnitDivine = p, TotalDivine = p };
        RuneshapeReader.MarkBest(lines);
    }

    /// <summary>
    /// Gems poe.ninja does not list: asked on the official trade site (web only, never the game), filling the prices
    /// already on screen as they arrive. Goes on if the overlay is closed, so the next press has them; a new press replaces it.
    /// </summary>
    private async Task PriceGemsAsync(PixelRect region, List<RuneshapeLine> lines, HashSet<string> searching, PriceBook book, CancellationToken ct)
    {
        try
        {
            foreach (var gem in searching.ToList())
            {
                double? price = null;
                try { price = await _gems.GetAsync(gem, book, ct); }
                catch (TradeBusyException ex) { Log.Info("gemas: " + ex.Message); searching.Clear(); }
                catch (Exception ex) when (ex is HttpRequestException or System.Text.Json.JsonException
                                              || ex is TaskCanceledException && !ct.IsCancellationRequested) { Log.Error("gema " + gem, ex); }
                Log.Info($"gema: {gem} = {(price is { } p ? PriceFormatter.Format(p, book.ExaltedPerDivine) : "sem preço")}");
                ct.ThrowIfCancellationRequested();
                searching.Remove(gem);
                FillKnownGems(lines, book.League);
                if (_expedition.IsShowing) _expedition.ShowLines(region, lines, book.ExaltedPerDivine, _itemIcons(), RewardsDuration, searching);
                if (searching.Count == 0) return;
            }
        }
        catch (OperationCanceledException) { }
        catch (Exception ex) { Log.Error("gemas", ex); }
    }

    /// <summary>Ritual Favours or War Spoils, from the image already captured by <see cref="OnExpeditionPressed"/>.</summary>
    private async Task PriceRewardGridAsync(PixelImage image, GridSpec grid, string title, PriceBook book, System.Diagnostics.Stopwatch sw)
    {
        var icons = _icons();
        if (icons is null) { _notify("Ainda carregando os ícones, tente em alguns segundos."); return; }
        var library = _uniques();
        var (cells, uniques) = await Task.Run(() => _scanner.ScanWithUniques(image, grid, icons, library));
        _stackReader ??= new StackCountReader();
        await _stackReader.ReadAsync(image, grid, cells);
        var valuation = InventoryPricer.Price(cells, book, uniques);
        foreach (var u in uniques.Where(u => u.Icon is null))
            Log.Info($"{title}: único não reconhecido em {u.Column},{u.Row} ({u.Width}×{u.Height}, {u.Score:0.00}/{u.SecondScore:0.00}{(library is null ? ", imagens ainda carregando" : "")})");
        Log.Info($"{title}: {valuation.Labels.Count} itens com preço, {valuation.UniquesWithoutPrice} únicos sem, melhor {valuation.Labels.MaxBy(l => l.TotalDivine)?.RefName ?? "-"} ({sw.ElapsedMilliseconds} ms)");
        _ritualOverlay.ShowValuation(grid, valuation, TimeSpan.FromSeconds(Math.Max(3, _settings.InventoryOverlaySeconds)),
            book.ExaltedPerDivine, _itemIcons(), CloseHint(_settings.ExpeditionHotkey), title, headerBelow: true, pickBest: true);
        if (_settings.SaveScans) _ = SaveScanAsync(image, cells, valuation, title.ToLowerInvariant().Replace(' ', '-') + "-");
    }

    private static async Task SaveExpeditionAsync(PixelImage image, IReadOnlyList<RuneshapeLine> lines)
    {
        try
        {
            var dir = Path.Combine(AppSettings.AppDataDirectory, "scans");
            Directory.CreateDirectory(dir);
            var stamp = "exp-" + DateTime.Now.ToString("yyyyMMdd-HHmmss");
            await ImageCodec.SavePngAsync(image, Path.Combine(dir, stamp + ".png"));
            await File.WriteAllLinesAsync(Path.Combine(dir, stamp + ".txt"),
                lines.Select(l => $"{l.Quantity}x\t{l.Name ?? "?"}\t{l.Similarity:0.00}\t{l.TotalDivine:0.0000}\t{l.RawText}"));
        }
        catch (Exception ex) { Log.Error("salvar expedition", ex); }
    }

    private static async Task SaveScanAsync(PixelImage image, IReadOnlyList<CellMatch> cells, InventoryValuation valuation, string prefix = "")
    {
        try
        {
            var dir = Path.Combine(AppSettings.AppDataDirectory, "scans");
            Directory.CreateDirectory(dir);
            var stamp = prefix + DateTime.Now.ToString("yyyyMMdd-HHmmss");
            await ImageCodec.SavePngAsync(image, Path.Combine(dir, stamp + ".png"));
            var lines = cells.Select(c => $"{c.Column},{c.Row}\t{(c.Empty ? "vazio" : c.Item?.RefName ?? "?")}\tx{c.StackSize}\t{c.Score:0.000}\t{c.SecondScore:0.000}");
            await File.WriteAllLinesAsync(Path.Combine(dir, stamp + ".txt"), lines.Append($"total\t{valuation.TotalText}"));
        }
        catch (Exception ex) { Log.Error("salvar scan", ex); }
    }

    /// <summary>Handler for the manual price-check press (mouse side button or keyboard hotkey).</summary>
    public async void OnPriceCheckPressed(ScreenPoint cursor)
    {
        if (_settings.RequireGameForeground && !GameWindow.IsForeground(_settings.GameWindowTitle)) return;
        if (Interlocked.Exchange(ref _busy, 1) == 1) return; // ignore presses while one is in flight
        try
        {
            var capture = await Task.Run(() => ClipboardCapture.CaptureOnce(_settings.CopyWithAlt, restorePrevious: _settings.RestoreClipboard));
            if (capture.Text is null)
            {
                Log.Info($"captura falhou em {capture.ElapsedMs} ms: {capture.Error}");
                Show(new PriceCheckResult(PriceCheckStatus.Error, "Sem item", Detail: capture.Error), cursor, $"{capture.ElapsedMs} ms");
                return;
            }

            if (_settings.SaveCaptures) SaveCapture(capture.Text);
            _clientIsPortuguese = capture.Text.TrimStart().StartsWith("Classe do Item", StringComparison.Ordinal);
            var result = _priceCheck.Check(capture.Text);
            Log.Info($"price check {capture.ElapsedMs} ms: {result.Status} \"{result.Title}\" → {result.EnglishName} = {result.UnitPrice}");
            Show(result, cursor, $"{capture.ElapsedMs} ms");
            if (result.Trade is not null) await PriceRareAsync(result, cursor, capture.ElapsedMs);
        }
        catch (Exception ex)
        {
            Log.Error("price check", ex);
            Show(new PriceCheckResult(PriceCheckStatus.Error, "Erro", Detail: ex.Message), cursor, "");
        }
        finally { Interlocked.Exchange(ref _busy, 0); }
    }

    private bool _clientIsPortuguese;
    private int _filterIndex = -1;
    private DateTime _filterAt = DateTime.MinValue;

    /// <summary>
    /// Handler for the bulk press: puts the next search text on the clipboard for the player to paste in the stash
    /// search box, where the game highlights every match. Nothing is read from or sent to the game.
    /// </summary>
    public void OnBulkFilterPressed()
    {
        if (_settings.RequireGameForeground && !GameWindow.IsForeground(_settings.GameWindowTitle)) return;
        if (_clientIsPortuguese) { _notify("O filtro de waystones e tablets só funciona com o jogo em inglês, por enquanto."); return; }
        var now = DateTime.UtcNow;
        _filterIndex = now - _filterAt < TimeSpan.FromSeconds(20) ? (_filterIndex + 1) % MapSearchFilters.All.Count : 0;
        _filterAt = now;
        var filter = MapSearchFilters.All[_filterIndex];
        if (!ClipboardCapture.TryWriteText(filter.Text)) { _notify("Não consegui copiar o filtro. Tente de novo."); return; }
        Log.Info($"filtro em massa: {filter.Name}");
        _notify($"Filtro {_filterIndex + 1} de {MapSearchFilters.All.Count}: {filter.Name}\n{filter.Explanation}\n" +
                $"Clique na busca do baú e aperte Ctrl+V. {_settings.BulkFilterHotkey} de novo troca o filtro.");
    }

    /// <summary>Tray action: price the text already on the clipboard (no keys sent). Useful to test outside the game.</summary>
    public void PriceCurrentClipboard()
    {
        var (x, y) = GameWindow.CursorPosition();
        var text = ClipboardCapture.TryReadText();
        Show(_priceCheck.Check(text), new ScreenPoint(x, y), "clipboard atual");
    }

    public void Show(PriceCheckResult result, ScreenPoint cursor, string timing)
    {
        var book = _prices.Current;
        var footer = book is null ? timing : $"{book.League} · preços de {book.FetchedAt.ToLocalTime():HH:mm} · {timing}";
        var icons = _itemIcons();
        var icon = icons?.Get(result.EnglishName);
        var seconds = Math.Max(result.Map is null ? 1 : 10, _settings.TooltipSeconds); // tablets and waystones have more to read
        _ui.Invoke(() => _overlay.ShowResult(result, cursor, footer, TimeSpan.FromSeconds(seconds),
            book?.ExaltedPerDivine ?? 0, icon, icons));
        if (icon is null && icons is not null && result.EnglishName is not null)
            _ = FetchIconLaterAsync(icons, result.EnglishName, cursor);
    }

    /// <summary>
    /// Rare item: one search on the official trade site for similar items (web only, never the game), then the
    /// tooltip is updated in place if it is still the one on screen.
    /// </summary>
    private async Task PriceRareAsync(PriceCheckResult pending, ScreenPoint cursor, long captureMs)
    {
        var book = _prices.Current;
        if (book is null || pending.Trade is null) return;
        var sw = System.Diagnostics.Stopwatch.StartNew();
        PriceCheckResult final;
        try
        {
            var estimate = await _trade.EstimateAsync(pending.Trade, book.League, book);
            final = PriceCheckService.WithTradeEstimate(pending, estimate, book);
            Log.Info($"trade: {pending.EnglishName} → {estimate.Total} anúncios, típico {estimate.Typical:0.####} div, {estimate.ModsUsed}/{estimate.ModsSearched} mods ({sw.ElapsedMilliseconds} ms) {estimate.SearchUrl}");
        }
        catch (TradeBusyException ex) { final = pending with { Detail = ex.Message, Trade = null }; }
        catch (Exception ex) when (ex is HttpRequestException or TaskCanceledException or System.Text.Json.JsonException)
        {
            Log.Error("trade", ex);
            final = pending with { Status = PriceCheckStatus.Error, Detail = "Não consegui consultar o site de trade agora.", Trade = null };
        }
        if (_overlay.Anchor == cursor) Show(final, cursor, $"{captureMs} ms + trade {sw.ElapsedMilliseconds} ms");
    }

    /// <summary>Uniques are not in the scanner's cache: download the icon once and add it to the open tooltip.</summary>
    private async Task FetchIconLaterAsync(ItemIcons icons, string englishName, ScreenPoint cursor)
    {
        var img = await icons.GetOrFetchAsync(englishName, _http);
        if (img is not null) _ui.Invoke(() => { if (_overlay.Anchor == cursor) _overlay.SetIcon(img); });
    }

    private static void SaveCapture(string text)
    {
        try
        {
            var dir = Path.Combine(AppSettings.AppDataDirectory, "captures");
            Directory.CreateDirectory(dir);
            File.WriteAllText(Path.Combine(dir, $"{DateTime.Now:yyyyMMdd-HHmmss-fff}.txt"), text);
        }
        catch (IOException ex) { Log.Error("salvar captura", ex); }
    }
}
