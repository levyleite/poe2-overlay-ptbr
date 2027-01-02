using System.Windows;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using Poe2Overlay.Core.Input;
using Poe2Overlay.Features;
using Poe2Overlay.Features.PriceCheck;
using Poe2Overlay.Pricing;
using Poe2Overlay.Vision;

namespace Poe2Overlay.App;

/// <summary>
/// Design preview: "Poe2Overlay.exe --preview &lt;outDir&gt; [inventory.png left top cellW cellH]" renders the tooltip
/// for a few sample items and the inventory layer over a saved screenshot, then exits. Never touches the game.
/// </summary>
internal static class Preview
{
    public static async Task RunAsync(string[] args)
    {
        var outDir = args[1];
        Directory.CreateDirectory(outDir);
        var settings = AppSettings.LoadOrCreate();
        var data = OverlayData.Load();
        using var prices = new PriceStore(settings);
        var book = await prices.RefreshAsync();
        using var http = PoeNinjaClient.CreateHttpClient(settings.UserAgent);
        var iconDir = Path.Combine(AppSettings.AppDataDirectory, "icons");
        var en = data.Indexes.First(i => i.Language == "en");
        var icons = new ItemIcons(en, iconDir);
        var service = new PriceCheckService(data.Parser, data.Indexes, () => book, data.Stats);

        string[] samples =
        [
            "Classe do Item: Itens Empilháveis\nRaridade: Moeda\nOrbe Divino\n--------\nTamanho da Pilha: 7/20\n",
            "Classe do Item: Itens Empilháveis\nRaridade: Moeda\nOrbe Exaltado\n--------\nTamanho da Pilha: 12/20\n",
            "Classe do Item: Armaduras de Corpo\nRaridade: Único\nTemporalis\nTraje de Seda\n--------\nNível do Item: 79\n",
            "Classe do Item: Anéis\nRaridade: Raro\nVórtice Sombrio\nAnel de Rubi\n--------\nNível do Item: 80\n",
            "Item Class: Tablet\nRarity: Rare\nCyclopean Challenge\nRitual Tablet\n--------\nItem Level: 79\n--------\nAdds Ritual Altars to a Map\n10 uses remaining\n--------\nMonsters have 10% increased Effectiveness\nMap has 30% increased Magic Monsters\nMap has 74% increased chance to contain Shrines\n",
            "Item Class: Tablet\nRarity: Rare\nDread Design\nAbyss Tablet\n--------\nItem Level: 79\n--------\nAdds Abysses to a Map\n7 uses remaining\n--------\nMonsters have 15% increased Effectiveness\n34% increased Gold found in Map\nAbyssal Monsters have 12% increased Effectiveness for each closed Pit, up to 100%\nAbysses in Map have 20% increased chance to lead to an Abyssal Depths\n",
            "Item Class: Waystones\nRarity: Rare\nForgotten Navigation\nWaystone (Tier 15)\n--------\nMonster Level: 79\nRevives Available: 0\nItem Rarity: +42%\nPack Size: +25%\nMonster Effectiveness: +13%\nWaystone Drop Chance: +110%\n--------\nItem Level: 79\n--------\nMonsters deal 17% of Damage as Extra Chaos\nMonsters have 11% increased Attack, Cast and Movement Speed\nMonsters are Evasive\n-8% maximum Player Resistances\nPlayers have 38% less Recovery Rate of Life and Energy Shield\n",
        ];
        var overlay = new OverlayWindow();
        for (var i = 0; i < samples.Length; i++)
        {
            var r = service.Check(samples[i]);
            var icon = await icons.GetOrFetchAsync(r.EnglishName, http);
            overlay.ShowResult(r, new ScreenPoint(200, 200), $"{book.League} · preços de {book.FetchedAt.ToLocalTime():HH:mm} · 18 ms",
                TimeSpan.FromSeconds(30), book.ExaltedPerDivine, icon, icons);
            overlay.BeginAnimation(UIElement.OpacityProperty, null);
            overlay.Opacity = 1;
            Save((FrameworkElement)overlay.Content, Path.Combine(outDir, $"tooltip-{i + 1}.png"));
            overlay.HideTooltip();
        }

        var sw = new SettingsWindow(new HotkeyChoice("Ctrl+D", "Ctrl+Shift+D", "Ctrl+Shift+E", "Ctrl+G", "I", true), _ => null)
        {
            Left = -10000, Top = -10000, ShowActivated = false,
        };
        sw.Show();
        Save((FrameworkElement)sw.Content, Path.Combine(outDir, "settings-window.png"));
        sw.Close();

        var toast = new ToastWindow();
        toast.ShowMessage("Atualizando para v0.2.3", "Baixando… 62%", progress: 0.62);
        toast.BeginAnimation(UIElement.OpacityProperty, null); toast.Opacity = 1;
        Save((FrameworkElement)toast.Content, Path.Combine(outDir, "toast-download.png"));
        toast.ShowMessage("Atualizado para v0.2.3 ✓", "- Ctrl+D não deixa mais a caixa do item presa na tela\n- Expedition some ao clicar", ToastWindow.Kind.Success);
        toast.BeginAnimation(UIElement.OpacityProperty, null); toast.Opacity = 1;
        Save((FrameworkElement)toast.Content, Path.Combine(outDir, "toast-done.png"));
        toast.Close();

        if (args.Length >= 7)
        {
            double D(int k) => double.Parse(args[k], System.Globalization.CultureInfo.InvariantCulture);
            var grid = new GridSpec(D(3), D(4), D(5), D(6), 12, 5);
            var library = await IconLibrary.LoadAsync(en, book, http, iconDir);
            var shot = await ImageCodec.LoadAsync(args[2]);
            var image = shot.Crop(grid.Bounds);
            var cells = new InventoryScanner().Scan(image, grid, library);
            await new StackCountReader().ReadAsync(image, grid, cells);
            var valuation = InventoryPricer.Price(cells, book);
            var layer = new GridOverlayWindow();
            layer.ShowValuation(grid, valuation, TimeSpan.FromSeconds(30), book.ExaltedPerDivine, icons, "Ctrl+Shift+D / Esc / I");
            layer.BeginAnimation(UIElement.OpacityProperty, null);
            layer.Opacity = 1;
            Save((FrameworkElement)layer.Content, Path.Combine(outDir, "inventory-layer.png"), layer.Width, layer.Height);
            layer.HideOverlay();

            foreach (var (title, ritualGrid) in new[] { ("Ritual", GridSpec.RitualFavours(0, 0, 1080)), ("War Spoils", GridSpec.WarSpoils(0, 0, 1080)) })
            {
                var ritualImage = shot.Crop(ritualGrid.Bounds);
                if (!GridDetector.IsOpen(ritualImage, ritualGrid)) continue;
                var uniqueIcons = await UniqueLibrary.LoadAsync(http, iconDir);
                var (ritualCells, uniques) = new InventoryScanner().ScanWithUniques(ritualImage, ritualGrid, library, uniqueIcons);
                await new StackCountReader().ReadAsync(ritualImage, ritualGrid, ritualCells);
                layer.ShowValuation(ritualGrid, InventoryPricer.Price(ritualCells, book, uniques), TimeSpan.FromSeconds(30),
                    book.ExaltedPerDivine, icons, "Ctrl+Shift+E / Esc / I", title, headerBelow: true, pickBest: true);
                layer.BeginAnimation(UIElement.OpacityProperty, null);
                layer.Opacity = 1;
                Save((FrameworkElement)layer.Content, Path.Combine(outDir, "reward-layer.png"), layer.Width, layer.Height);
                layer.HideOverlay();
            }

            // Expedition panel: half of the gems already priced, the others still being searched
            var region = new Core.Capture.PixelRect(50, 145, 500, 575);
            var lines = (await new RuneshapeReader().ReadAsync(shot.Crop(region), book, data.GemNames)).ToList();
            if (lines.Count > 0)
            {
                var gems = new GemPricer(new TradeClient(http), Path.Combine(AppSettings.AppDataDirectory, "cache", "gems.json"));
                for (var i = 0; i < lines.Count - 2; i++)
                    if (lines[i].IsGem && gems.TryGetKnown(lines[i].Name!, book.League, out var p)) lines[i] = lines[i] with { UnitDivine = p, TotalDivine = p };
                RuneshapeReader.MarkBest(lines);
                var column = new ExpeditionOverlayWindow();
                column.ShowLines(region, lines, book.ExaltedPerDivine, icons, TimeSpan.FromSeconds(30),
                    lines.Where(l => l.IsGem && l.TotalDivine is null).Select(l => l.Name!).ToHashSet());
                column.BeginAnimation(UIElement.OpacityProperty, null);
                column.Opacity = 1;
                Save((FrameworkElement)column.Content, Path.Combine(outDir, "expedition-layer.png"), column.Width, column.Height);
                column.HideOverlay();
            }

            var stashArea = StashLocator.TabArea(0, 0, 1080);
            if (StashLocator.Locate(shot.Crop(stashArea), stashArea) is { } stash)
            {
                var stashImage = shot.Crop(stash.Bounds);
                var stashCells = new InventoryScanner().Scan(stashImage, stash, library);
                await new StackCountReader().ReadAsync(stashImage, stash, stashCells);
                layer.ShowValuation(stash, InventoryPricer.Price(stashCells, book), TimeSpan.FromSeconds(30),
                    book.ExaltedPerDivine, icons, "Ctrl+Shift+D / Esc / I", "Baú", headerBelow: true);
                layer.BeginAnimation(UIElement.OpacityProperty, null);
                layer.Opacity = 1;
                Save((FrameworkElement)layer.Content, Path.Combine(outDir, "stash-layer.png"), layer.Width, layer.Height);
                layer.HideOverlay();
            }
        }
    }

    private static void Save(FrameworkElement element, string path, double? width = null, double? height = null)
    {
        element.UpdateLayout();
        var w = width ?? element.ActualWidth;
        var h = height ?? element.ActualHeight;
        var bmp = new RenderTargetBitmap((int)Math.Ceiling(w * 2), (int)Math.Ceiling(h * 2), 192, 192, PixelFormats.Pbgra32);
        bmp.Render(element);
        var enc = new PngBitmapEncoder();
        enc.Frames.Add(BitmapFrame.Create(bmp));
        using var fs = File.Create(path);
        enc.Save(fs);
    }
}
