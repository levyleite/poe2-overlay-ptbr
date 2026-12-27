using Poe2Overlay.Pricing;
﻿using System.Diagnostics;
using System.Text;
using Poe2Overlay.Features;
using Poe2Overlay.Features.PriceCheck;
using Poe2Overlay.Vision;
using System.Globalization;
using Windows.Globalization;
using Windows.Graphics.Imaging;
using Windows.Media.Ocr;
using Windows.Storage;

Console.OutputEncoding = Encoding.UTF8;

// Dev/spike tool. Never touches the game: it reads files you give it and calls poe.ninja.
//   poe2ov leagues              → M0 (d): list poe.ninja leagues
//   poe2ov price <file|->       → M1: price a saved Ctrl+Alt+C text (pt-BR or en)
//   poe2ov ocr <image> [pt-BR]  → M0 (c): Windows.Media.Ocr on a screenshot
switch (args.FirstOrDefault()?.ToLowerInvariant())
{
    case "leagues": return await Leagues();
    case "price" when args.Length >= 2: return await Price(args[1]);
    case "scan" when args.Length >= 6: return await Scan(args);
    case "stash" when args.Length >= 2: return await Scan(args);
    case "runeshape" when args.Length >= 6: return await Runeshape(args);
    case "digits" when args.Length >= 2: return await Digits(args);
    case "rare" when args.Length >= 2: return await Rare(args);
    case "ocr" when args.Length >= 2: return await Ocr(args[1], args.Length >= 3 ? args[2] : "pt-BR");
    default:
        Console.WriteLine("uso: poe2ov leagues | price <arquivo.txt|-> | ocr <imagem.png> [idioma] | stash <print.png> | scan <print.png> <left> <top> <cellW> <cellH> [cols rows] | runeshape <print.png> <x> <y> <w> <h>");
        return 2;
}

static async Task<int> Leagues()
{
    using var store = new PriceStore(AppSettings.LoadOrCreate());
    foreach (var l in await store.Ninja.GetLeaguesAsync()) Console.WriteLine($"{l.Id}");
    return 0;
}

static async Task<int> Price(string path)
{
    var text = path == "-" ? await Console.In.ReadToEndAsync() : await File.ReadAllTextAsync(path);
    var sw = Stopwatch.StartNew();
    var data = OverlayData.Load();
    Console.WriteLine($"dados EE2: {string.Join(", ", data.Indexes.Select(i => $"{i.Language}={i.Count}"))} ({sw.ElapsedMilliseconds} ms)");

    using var store = new PriceStore(AppSettings.LoadOrCreate());
    sw.Restart();
    var book = await store.RefreshAsync(new Progress<string>(m => { if (m.StartsWith("aviso")) Console.WriteLine(m); }));
    Console.WriteLine($"preços ({store.Source}): {book.League}, {book.StackableCount} empilháveis, {book.UniqueCount} únicos, 1 Div = {book.ExaltedPerDivine} Ex ({sw.ElapsedMilliseconds} ms)");

    sw.Restart();
    var r = new PriceCheckService(data.Parser, data.Indexes, () => store.Current).Check(text);
    Console.WriteLine($"[{r.Status}] {r.Title}{(r.EnglishName is null ? "" : $" ({r.EnglishName})")}");
    if (r.UnitPrice is not null) Console.WriteLine($"  unidade: {r.UnitPrice}");
    if (r.StackPrice is not null) Console.WriteLine($"  pilha ({r.StackSize}): {r.StackPrice}");
    if (r.Detail is not null) Console.WriteLine($"  {r.Detail}");
    Console.WriteLine($"  ({sw.Elapsed.TotalMilliseconds:0.0} ms)");
    return r.Status == PriceCheckStatus.Error ? 1 : 0;
}

static async Task<int> Ocr(string imagePath, string language)
{
    var engine = OcrEngine.TryCreateFromLanguage(new Language(language));
    if (engine is null)
    {
        Console.WriteLine($"OCR '{language}' indisponível. Instale: Configurações → Hora e idioma → Idioma e região → Português (Brasil) → Opções → Reconhecimento óptico de caracteres.");
        Console.WriteLine("Idiomas instalados: " + string.Join(", ", OcrEngine.AvailableRecognizerLanguages.Select(l => l.LanguageTag)));
        return 1;
    }
    var file = await StorageFile.GetFileFromPathAsync(Path.GetFullPath(imagePath));
    using var stream = await file.OpenAsync(FileAccessMode.Read);
    var decoder = await BitmapDecoder.CreateAsync(stream);
    using var bitmap = await decoder.GetSoftwareBitmapAsync(BitmapPixelFormat.Bgra8, BitmapAlphaMode.Premultiplied);

    var sw = Stopwatch.StartNew();
    var result = await engine.RecognizeAsync(bitmap);
    sw.Stop();
    foreach (var line in result.Lines) Console.WriteLine(line.Text);
    Console.WriteLine($"-- {result.Lines.Count} linhas, {bitmap.PixelWidth}x{bitmap.PixelHeight}, {sw.ElapsedMilliseconds} ms ({engine.RecognizerLanguage.LanguageTag})");
    return 0;
}

// Inventory mode on a saved screenshot: same scanner, OCR and pricing as the app.
static async Task<int> Scan(string[] a)
{
    double D(int i) => double.Parse(a[i], CultureInfo.InvariantCulture);
    var cols = a.Length > 6 ? int.Parse(a[6]) : 12;
    var rows = a.Length > 7 ? int.Parse(a[7]) : 5;
    var shot = await ImageCodec.LoadAsync(a[1]);
    GridSpec grid;
    if (a[0] == "stash")
    {
        var area = StashLocator.TabArea(0, 0, 1080);
        var t = Stopwatch.StartNew();
        var found = StashLocator.Locate(shot.Crop(area), area);
        Console.WriteLine($"baú: {(found is null ? "não encontrado" : $"{found.Left},{found.Top} {found.Columns}x{found.Rows}")} ({t.ElapsedMilliseconds} ms)");
        if (found is null) return 1;
        grid = found;
    }
    else grid = new GridSpec(D(2), D(3), D(4), D(5), cols, rows);

    var data = OverlayData.Load();
    using var store = new PriceStore(AppSettings.LoadOrCreate());
    var book = await store.RefreshAsync();
    using var http = Poe2Overlay.Pricing.PoeNinjaClient.CreateHttpClient("poe2-overlay-ptbr/0.1");
    var sw = Stopwatch.StartNew();
    var lib = await IconLibrary.LoadAsync(data.Indexes.First(i => i.Language == "en"), book, http,
        Path.Combine(AppSettings.AppDataDirectory, "icons"), new Progress<string>(Console.WriteLine));
    Console.WriteLine($"biblioteca: {lib.Candidates.Count} ícones ({sw.ElapsedMilliseconds} ms)");

    var image = shot.Crop(grid.Bounds);
    sw.Restart();
    var cells = new InventoryScanner().Scan(image, grid, lib);
    var scanMs = sw.ElapsedMilliseconds;
    await new StackCountReader { DebugDirectory = Environment.GetEnvironmentVariable("POE2OV_OCR_DEBUG") }.ReadAsync(image, grid, cells);
    var val = InventoryPricer.Price(cells, book);
    Console.WriteLine($"scan {scanMs} ms + OCR {sw.ElapsedMilliseconds - scanMs} ms");
    foreach (var c in cells.Where(c => !c.Empty))
        Console.WriteLine($"  ({c.Column,2},{c.Row}) {(c.Item is null ? "?" : c.Resolved.RefName),-32} x{c.StackSize,-4} {c.Score:0.00}/{c.SecondScore:0.00}{(c.Numeral is { } tb ? $"  [numeral: {tb}]" : "")}   <{c.Closest}>");
    Console.WriteLine($"total: {val.TotalText} · {val.Labels.Count} itens · {val.Unrecognized} não reconhecidos");
    return 0;
}

// Expedition "Runeshape Combinations" panel on a saved screenshot.
static async Task<int> Runeshape(string[] a)
{
    int I(int i) => int.Parse(a[i], CultureInfo.InvariantCulture);
    using var store = new PriceStore(AppSettings.LoadOrCreate());
    var book = await store.RefreshAsync();
    var shot = await ImageCodec.LoadAsync(a[1]);
    var panel = shot.Crop(new Poe2Overlay.Core.Capture.PixelRect(I(2), I(3), I(4), I(5)));
    var sw = Stopwatch.StartNew();
    var lines = (await new RuneshapeReader().ReadAsync(panel, book, OverlayData.Load().GemNames)).ToList();
    Console.WriteLine($"{lines.Count} linhas ({sw.ElapsedMilliseconds} ms)");
    using var http = PoeNinjaClient.CreateHttpClient(AppSettings.LoadOrCreate().UserAgent);
    var gems = new GemPricer(new TradeClient(http), Path.Combine(AppSettings.AppDataDirectory, "cache", "gems.json"));
    for (var i = 0; i < lines.Count; i++)
        if (lines[i].IsGem) { var p = await gems.GetAsync(lines[i].Name!, book); lines[i] = lines[i] with { UnitDivine = p, TotalDivine = p }; }
    RuneshapeReader.MarkBest(lines);
    Console.WriteLine($"gemas: {sw.ElapsedMilliseconds} ms");
    foreach (var l in lines)
    {
        var total = (l.UnknownQuantity ? l.UnitDivine : l.TotalDivine) is { } t ? Poe2Overlay.Pricing.PriceFormatter.Format(t, book.ExaltedPerDivine) : "sem preço";
        Console.WriteLine($"  {(l.IsBest ? "★" : " ")} y={l.Top,3}-{l.Bottom,-3} {l.Quantity}x {l.Name ?? "?"} ({l.Similarity:0.00}) = {total}   [ocr: {l.RawText}]");
    }
    return 0;
}

// Glyph signatures of the stack numbers in a screenshot (to build DigitTemplates).
static async Task<int> Digits(string[] a)
{
    double D(int i) => double.Parse(a[i], CultureInfo.InvariantCulture);
    var shot = await ImageCodec.LoadAsync(a[1]);
    var area = StashLocator.TabArea(0, 0, 1080);
    var grid = a.Length >= 6 ? new GridSpec(D(2), D(3), D(4), D(5), 12, 5) : StashLocator.Locate(shot.Crop(area), area);
    if (grid is null) return 1;
    var image = shot.Crop(grid.Bounds);
    for (var row = 0; row < grid.Rows; row++)
    for (var col = 0; col < grid.Columns; col++)
    {
        var cell = grid.CellInImage(col, row);
        var crop = image.Crop(new Poe2Overlay.Core.Capture.PixelRect(cell.X - 1, cell.Y - 1,
            (int)Math.Round(cell.Width * StackCountReader.CropWidth), (int)Math.Round(cell.Height * StackCountReader.CropHeight)));
        if (StackCountReader.ExtractDigits(crop, out var n, out var sigs) is null) continue;
        Console.WriteLine($"{col},{row}\t{string.Join(" ", sigs)}");
    }
    return 0;
}

// Rare item from a clipboard text file: recognized mods, trade search, estimate.
static async Task<int> Rare(string[] a)
{
    var text = a[1] == "-" ? Console.In.ReadToEnd() : File.ReadAllText(a[1]);
    var settings = AppSettings.LoadOrCreate();
    var data = OverlayData.Load();
    using var store = new PriceStore(settings);
    var book = await store.RefreshAsync();
    var service = new Poe2Overlay.Features.PriceCheck.PriceCheckService(data.Parser, data.Indexes, () => book, data.Stats);
    var r = service.Check(text);
    Console.WriteLine($"{r.Status} {r.Title} → {r.EnglishName} · {r.Detail}");
    if (r.Trade is null) return 1;
    foreach (var m in r.Trade.Mods) Console.WriteLine($"  {m.Kind,-9} {m.TradeId,-28} {m.Value,8} {m.Line}");
    Console.WriteLine($"  linhas não reconhecidas: {r.Trade.UnrecognizedLines}");
    using var http = PoeNinjaClient.CreateHttpClient(settings.UserAgent);
    var sw = Stopwatch.StartNew();
    var e = await new TradeClient(http).EstimateAsync(r.Trade, book.League, book);
    var final = Poe2Overlay.Features.PriceCheck.PriceCheckService.WithTradeEstimate(r, e, book);
    Console.WriteLine($"trade {sw.ElapsedMilliseconds} ms: {e.Total} anúncios, {e.ModsUsed}/{e.ModsSearched} mods");
    Console.WriteLine("  preços: " + string.Join("  ", e.PricesDivine.Select(p => PriceFormatter.Format(p, book.ExaltedPerDivine))));
    Console.WriteLine($"  → {final.PriceLabel} {(final.UnitDivine is { } u ? PriceFormatter.Format(u, book.ExaltedPerDivine) : "-")} · {final.Detail}");
    Console.WriteLine("  " + e.SearchUrl);
    return 0;
}
