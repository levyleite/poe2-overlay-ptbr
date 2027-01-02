using System.Diagnostics;
using System.Windows;
using System.Windows.Interop;
using System.Windows.Threading;
using Poe2Overlay.Core.Capture;
using Poe2Overlay.Core.Input;
using Poe2Overlay.Features;
using Poe2Overlay.Features.PriceCheck;
using Poe2Overlay.Vision;
using Poe2Overlay.Pricing;
using WinForms = System.Windows.Forms;

namespace Poe2Overlay.App;

public partial class App : Application
{
    private const int PriceHotkeyId = 0xB001;
    private const int InventoryHotkeyId = 0xB002;
    private const int ExpeditionHotkeyId = 0xB003;
    private const int BulkFilterHotkeyId = 0xB004;

    private AppSettings _settings = null!;
    private PriceStore _prices = null!;
    private OverlayWindow _overlay = null!;
    private GridOverlayWindow _gridOverlay = null!;
    private GridOverlayWindow _ritualOverlay = null!;
    private GridOverlayWindow _stashOverlay = null!;
    private ExpeditionOverlayWindow _expedition = null!;
    private OverlayData _data = null!;
    private volatile IconLibrary? _icons;
    private volatile UniqueLibrary? _uniques;
    private ItemIcons? _itemIcons;
    private HttpClient? _cdnHttp;
    private HotkeyRouter _router = null!;
    private MouseHook? _mouseHook;
    private KeyboardHook? _keyboardHook;
    private volatile HashSet<int> _closeKeys = [];
    private HwndSource? _hotkeySource;
    private WinForms.NotifyIcon? _tray;
    private DispatcherTimer? _refreshTimer;
    private MouseSideButton _priceButton;
    private int _hidePending;

    private static Mutex? _singleInstance;
    private DateTime _lastUpdateCheck = DateTime.MinValue;
    private bool _updating;
    private bool _startedByUpdater;

    protected override async void OnStartup(StartupEventArgs e)
    {
        base.OnStartup(e);
        DispatcherUnhandledException += (_, ex) => { Log.Error("UI", ex.Exception); ex.Handled = true; };
        Updater.CleanupOld();
        _startedByUpdater = e.Args.Contains("--updated");

        if (e.Args.Length >= 2 && e.Args[0] == "--preview")
        {
            try { await Preview.RunAsync(e.Args); }
            catch (Exception ex) { Log.Error("preview", ex); }
            Shutdown();
            return;
        }

        // one overlay at a time; after a self-update the old process may still be closing
        _singleInstance = new Mutex(false, @"Local\Poe2OverlayPtBr");
        bool owned;
        try { owned = _singleInstance.WaitOne(e.Args.Contains("--updated") ? TimeSpan.FromSeconds(15) : TimeSpan.Zero); }
        catch (AbandonedMutexException) { owned = true; }
        if (!owned)
        {
            MessageBox.Show("O Poe2 Overlay já está aberto (veja o ícone perto do relógio).", "Poe2 Overlay", MessageBoxButton.OK, MessageBoxImage.Information);
            Shutdown();
            return;
        }

        try
        {
            _settings = AppSettings.LoadOrCreate();
            _data = OverlayData.Load();
            ApplyDefaultInventoryGrid();
            _prices = new PriceStore(_settings);
            var priceCheck = new PriceCheckService(_data.Parser, _data.Indexes, () => _prices.Current, _data.Stats);
            _overlay = new OverlayWindow();
            new WindowInteropHelper(_overlay).EnsureHandle();
            _gridOverlay = new GridOverlayWindow();
            new WindowInteropHelper(_gridOverlay).EnsureHandle();
            _ritualOverlay = new GridOverlayWindow();
            new WindowInteropHelper(_ritualOverlay).EnsureHandle();
            _stashOverlay = new GridOverlayWindow();
            new WindowInteropHelper(_stashOverlay).EnsureHandle();
            _expedition = new ExpeditionOverlayWindow();
            new WindowInteropHelper(_expedition).EnsureHandle();
            _cdnHttp = PoeNinjaClient.CreateHttpClient(_settings.UserAgent);
            _itemIcons = new ItemIcons(_data.Indexes.First(i => i.Language == "en"), Path.Combine(AppSettings.AppDataDirectory, "icons"));
            _router = new HotkeyRouter(_settings, priceCheck, _prices, _overlay, _gridOverlay, _expedition, ExpeditionRegion,
                _ritualOverlay, RitualGrid, WarSpoilsGrid, _stashOverlay, StashArea, () => _icons, () => _uniques, () => _itemIcons, _data.GemNames, _cdnHttp,
                text => Notify(text, WinForms.ToolTipIcon.Info), Dispatcher);
        }
        catch (Exception ex)
        {
            Log.Error("inicialização", ex);
            MessageBox.Show($"Não foi possível iniciar o overlay:\n\n{ex.Message}", "Poe2 Overlay", MessageBoxButton.OK, MessageBoxImage.Error);
            Shutdown(1);
            return;
        }

        CreateTray();
        var updated = Updater.TakePending();
        if (updated is null && _startedByUpdater) // an older version did the update and left no notes
            updated = new Updater.UpdateInfo("", "v" + Updater.Current, "");
        if (updated is not null)
        {
            var notes = string.Join("\n", updated.Notes.Replace("\r", "").Split('\n').Select(l => l.Trim()).Where(l => l.Length > 0).Take(4));
            Toast.ShowMessage($"Atualizado para {updated.To} ✓", string.IsNullOrEmpty(notes) ? "Tudo pronto." : notes,
                              ToastWindow.Kind.Success, duration: TimeSpan.FromSeconds(12));
            _holdInfoUntil = DateTime.UtcNow.AddSeconds(12);
            Log.Info($"atualização concluída: {updated.From} → {updated.To}");
        }
        StartInput();
        Log.Info($"iniciado; botão={_settings.MouseButton} tecla={_settings.KeyboardHotkey} liga={_settings.League}");

        // Prices: web API polling only (poe.ninja). It never touches the game.
        _refreshTimer = new DispatcherTimer { Interval = TimeSpan.FromMinutes(Math.Max(5, _settings.PriceCacheMinutes)) };
        _refreshTimer.Tick += async (_, _) => await RefreshPricesAsync(quiet: true);
        _refreshTimer.Start();
        await RefreshPricesAsync(quiet: false);
    }

    private void StartInput()
    {
        _priceButton = Enum.TryParse<MouseSideButton>(_settings.MouseButton, ignoreCase: true, out var b) ? b : MouseSideButton.None;

        _mouseHook = new MouseHook
        {
            ShouldSwallow = button => _settings.SwallowMouseButton && button == _priceButton && GameWindow.IsForeground(_settings.GameWindowTitle),
        };
        _mouseHook.SideButtonDown += (button, point) =>
        {
            if (button == _priceButton) Dispatcher.BeginInvoke(() => _router.OnPriceCheckPressed(point));
        };
        _mouseHook.Moved += OnMouseMoved;
        // picking (or rerolling) a reward, or closing the panel, is a click: the Expedition / Ritual prices no longer apply
        _mouseHook.Clicked += _ =>
        {
            if (_expedition.IsShowing || _ritualOverlay.IsShowing)
                Dispatcher.BeginInvoke(() => { _expedition.HideOverlay(); _ritualOverlay.HideOverlay(); });
            // with the stash open a click changes tab or moves an item: neither panel's prices apply any more
            if (_stashOverlay.IsShowing)
                Dispatcher.BeginInvoke(() => { _stashOverlay.HideOverlay(); _gridOverlay.HideOverlay(); });
        };
        try { _mouseHook.Start(); }
        catch (Exception ex) { Log.Error("mouse hook", ex); }

        // Esc / I hide our prices when the player closes the inventory. Listen only: the game still gets the key.
        _closeKeys = _settings.OverlayCloseKeys.Select(k => KeyboardHook.TryParseKey(k, out var vk) ? vk : 0).Where(vk => vk != 0).ToHashSet();
        if (_closeKeys.Count > 0)
        {
            _keyboardHook = new KeyboardHook();
            _keyboardHook.KeyDown += vk =>
            {
                if (_closeKeys.Contains(vk) && (_gridOverlay.IsShowing || _ritualOverlay.IsShowing || _stashOverlay.IsShowing || _expedition.IsShowing || _overlay.Anchor is not null))
                    Dispatcher.BeginInvoke(() => { _gridOverlay.HideOverlay(); _ritualOverlay.HideOverlay(); _stashOverlay.HideOverlay(); _expedition.HideOverlay(); _overlay.HideTooltip(); });
            };
            try { _keyboardHook.Start(); }
            catch (Exception ex) { Log.Error("keyboard hook", ex); }
        }

        _hotkeySource = new HwndSource(new HwndSourceParameters("Poe2OverlayHotkeys") { Width = 0, Height = 0, WindowStyle = 0 });
        _hotkeySource.AddHook(HotkeyWndProc);
        RegisterHotkey(_settings.KeyboardHotkey, PriceHotkeyId);
        RegisterHotkey(_settings.InventoryHotkey, InventoryHotkeyId);
        RegisterHotkey(_settings.ExpeditionHotkey, ExpeditionHotkeyId);
        RegisterHotkey(_settings.BulkFilterHotkey, BulkFilterHotkeyId);
    }

    private SettingsWindow? _settingsWindow;

    private void OpenSettings()
    {
        if (_settingsWindow is not null) { _settingsWindow.Activate(); return; }
        var close = _settings.OverlayCloseKeys.FirstOrDefault(k => !k.Equals("Escape", StringComparison.OrdinalIgnoreCase)
                                                                   && !k.Equals("Esc", StringComparison.OrdinalIgnoreCase)) ?? "";
        var current = new HotkeyChoice(_settings.KeyboardHotkey, _settings.InventoryHotkey, _settings.ExpeditionHotkey, _settings.BulkFilterHotkey, close, _settings.AutoUpdate);
        _settingsWindow = new SettingsWindow(current, ApplyHotkeys);
        _settingsWindow.Closed += (_, _) => _settingsWindow = null;
        _settingsWindow.Show();
        _settingsWindow.Activate();
    }

    /// <summary>Re-registers the hotkeys; on any failure puts the old ones back. Returns an error text or null.</summary>
    private string? ApplyHotkeys(HotkeyChoice c)
    {
        var handle = _hotkeySource!.Handle;
        var ids = new[] { PriceHotkeyId, InventoryHotkeyId, ExpeditionHotkeyId, BulkFilterHotkeyId };
        var old = new[] { _settings.KeyboardHotkey, _settings.InventoryHotkey, _settings.ExpeditionHotkey, _settings.BulkFilterHotkey };
        var wanted = new[] { c.Price, c.Inventory, c.Expedition, c.BulkFilter };
        foreach (var id in ids) KeyboardHotkey.Unregister(handle, id);

        string? error = null;
        for (var i = 0; i < ids.Length && error is null; i++)
            if (KeyboardHotkey.TryParse(wanted[i], out var hk) && !hk.Register(handle, ids[i]))
                error = $"A tecla {hk.Text} já está em uso por outro programa. Escolha outra.";
        if (error is not null)
        {
            foreach (var id in ids) KeyboardHotkey.Unregister(handle, id);
            for (var i = 0; i < ids.Length; i++)
                if (KeyboardHotkey.TryParse(old[i], out var hk)) hk.Register(handle, ids[i]);
            return error;
        }

        _settings.KeyboardHotkey = c.Price;
        _settings.InventoryHotkey = c.Inventory;
        _settings.ExpeditionHotkey = c.Expedition;
        _settings.BulkFilterHotkey = c.BulkFilter;
        _settings.OverlayCloseKeys = string.IsNullOrEmpty(c.CloseKey) ? ["Escape"] : ["Escape", c.CloseKey];
        _settings.AutoUpdate = c.AutoUpdate;
        _closeKeys = _settings.OverlayCloseKeys.Select(k => KeyboardHook.TryParseKey(k, out var vk) ? vk : 0).Where(vk => vk != 0).ToHashSet();
        _settings.Save();
        Log.Info($"teclas: item {c.Price}, inventário {c.Inventory}, expedition {c.Expedition}, filtro {c.BulkFilter}, fechar Esc/{c.CloseKey}");
        Notify($"Teclas salvas.\nItem: {c.Price} · Inventário: {c.Inventory} · Expedition: {c.Expedition} · Filtro: {c.BulkFilter}", WinForms.ToolTipIcon.Info);
        return null;
    }

    private void RegisterHotkey(string text, int id)
    {
        if (string.IsNullOrWhiteSpace(text)) return;
        if (!KeyboardHotkey.TryParse(text, out var hotkey))
            Notify($"Tecla inválida em settings.json: \"{text}\".", WinForms.ToolTipIcon.Warning);
        else if (!hotkey.Register(_hotkeySource!.Handle, id))
            Notify($"A tecla {hotkey.Text} já está em uso por outro programa.", WinForms.ToolTipIcon.Warning);
    }

    /// <summary>
    /// Known layout for 1920×1080 (measured on a real screenshot). Other resolutions start uncalibrated;
    /// the tray menu "Calibrar inventário" fixes any of them by pointing at two cells.
    /// </summary>
    /// <summary>
    /// Runeshape reward list: from settings, or scaled from the 1080p measurement (the panel is left-anchored and the
    /// game UI scales with the screen height).
    /// </summary>
    private Core.Capture.PixelRect ExpeditionRegion()
    {
        if (_settings.ExpeditionRegion is { Width: > 0, Height: > 0 } r) return new(r.X, r.Y, r.Width, r.Height);
        var screen = WinForms.Screen.PrimaryScreen?.Bounds ?? new System.Drawing.Rectangle(0, 0, 1920, 1080);
        var k = screen.Height / 1080.0;
        return new(screen.X + (int)(50 * k), screen.Y + (int)(145 * k), (int)(500 * k), (int)(575 * k));
    }

    /// <summary>Ritual Favours grid (12×10): from settings, or scaled from the 1080p measurement.</summary>
    private GridSpec RitualGrid()
    {
        if (_settings.RitualGrid is { CellWidth: > 0, CellHeight: > 0 } g) return new(g.Left, g.Top, g.CellWidth, g.CellHeight, g.Columns, g.Rows);
        var screen = WinForms.Screen.PrimaryScreen?.Bounds ?? new System.Drawing.Rectangle(0, 0, 1920, 1080);
        return GridSpec.RitualFavours(screen.X, screen.Y, screen.Height);
    }

    private static GridSpec WarSpoilsGrid()
    {
        var screen = WinForms.Screen.PrimaryScreen?.Bounds ?? new System.Drawing.Rectangle(0, 0, 1920, 1080);
        return GridSpec.WarSpoils(screen.X, screen.Y, screen.Height);
    }

    private Core.Capture.PixelRect StashArea()
    {
        var screen = WinForms.Screen.PrimaryScreen?.Bounds ?? new System.Drawing.Rectangle(0, 0, 1920, 1080);
        return StashLocator.TabArea(screen.X, screen.Y, screen.Height);
    }

    private void ApplyDefaultInventoryGrid()
    {
        if (_settings.InventoryGrid is not null) return;
        var screen = WinForms.Screen.PrimaryScreen?.Bounds;
        if (screen is { Width: 1920, Height: 1080 })
            _settings.InventoryGrid = new GridSettings { Left = 1269.75, Top = 590, CellWidth = 52.75, CellHeight = 52.6, Columns = 12, Rows = 5 };
    }

    /// <summary>Downloads (once) and loads the icons of every priced 1×1 item. Web CDN only; never the game.</summary>
    private async Task LoadIconsAsync()
    {
        var book = _prices.Current;
        if (book is null) return;
        try
        {
            var index = _data.Indexes.First(i => i.Language == "en");
            var progress = new Progress<string>(m => Log.Info(m));
            _icons = await IconLibrary.LoadAsync(index, book, _cdnHttp!, Path.Combine(AppSettings.AppDataDirectory, "icons"), progress);
            _uniques = await UniqueLibrary.LoadAsync(_cdnHttp!, Path.Combine(AppSettings.AppDataDirectory, "icons"), progress);
        }
        catch (Exception ex) { Log.Error("ícones", ex); }
    }

    private nint HotkeyWndProc(nint hwnd, int msg, nint wParam, nint lParam, ref bool handled)
    {
        if (msg == KeyboardHotkey.WmHotkey && (wParam == PriceHotkeyId || wParam == InventoryHotkeyId || wParam == ExpeditionHotkeyId || wParam == BulkFilterHotkeyId))
        {
            handled = true;
            var (x, y) = GameWindow.CursorPosition();
            if (wParam == PriceHotkeyId) _router.OnPriceCheckPressed(new ScreenPoint(x, y));
            else if (wParam == InventoryHotkeyId) _router.OnInventoryPressed(new ScreenPoint(x, y));
            else if (wParam == BulkFilterHotkeyId) _router.OnBulkFilterPressed();
            else _router.OnExpeditionPressed();
        }
        return 0;
    }

    /// <summary>Hook thread: hide the tooltip once the cursor moves away. Listening only, no capture.</summary>
    private void OnMouseMoved(ScreenPoint p)
    {
        var anchor = _overlay.Anchor;
        if (anchor is null || _settings.HideOnMoveDistance <= 0) return;
        var dx = p.X - anchor.Value.X;
        var dy = p.Y - anchor.Value.Y;
        if (dx * dx + dy * dy < _settings.HideOnMoveDistance * _settings.HideOnMoveDistance) return;
        if (Interlocked.Exchange(ref _hidePending, 1) == 1) return;
        Dispatcher.BeginInvoke(() => { _overlay.HideTooltip(); Interlocked.Exchange(ref _hidePending, 0); });
    }

    private async Task RefreshPricesAsync(bool quiet)
    {
        SetTrayText("Carregando preços…");
        try
        {
            var progress = new Progress<string>(m => { if (m.StartsWith("aviso", StringComparison.Ordinal)) Log.Info(m); });
            var book = await _prices.RefreshAsync(progress);
            SetTrayText($"{book.League}: {book.StackableCount + book.UniqueCount} preços · 1 Div = {book.ExaltedPerDivine:0} Ex");
            Log.Info($"preços carregados ({_prices.Source}): {book.League}, {book.StackableCount} empilháveis, {book.UniqueCount} únicos, 1 div = {book.ExaltedPerDivine} ex");
            if (!quiet) Notify($"Pronto. Liga {book.League}.\nItem: {_settings.KeyboardHotkey} · Inventário: {_settings.InventoryHotkey} · Expedition: {_settings.ExpeditionHotkey}", WinForms.ToolTipIcon.Info);
            if (_icons is null || _uniques is null) await LoadIconsAsync();
            if (DateTime.UtcNow - _lastUpdateCheck > TimeSpan.FromHours(6)) _ = CheckForUpdateAsync(manual: false);
        }
        catch (Exception ex)
        {
            Log.Error("preços", ex);
            SetTrayText("Erro ao carregar preços");
            if (!quiet) Notify($"Erro ao carregar preços: {ex.Message}", WinForms.ToolTipIcon.Error);
        }
    }

    private async Task CheckForUpdateAsync(bool manual)
    {
        if (_updating || _cdnHttp is null) return;
        if (!_settings.AutoUpdate && !manual) return;
        _lastUpdateCheck = DateTime.UtcNow;
        try
        {
            var release = await Updater.CheckAsync(_cdnHttp, _settings.UpdateRepo);
            var current = Updater.Current;
            if (release is null || release.Version <= current)
            {
                Log.Info($"atualização: nada novo (atual {current}, último {release?.Tag ?? "-"})");
                if (manual) Notify($"Você já está na versão mais nova ({current}).", WinForms.ToolTipIcon.Info);
                return;
            }
            if (!Updater.CanSelfUpdate)
            {
                Log.Info($"atualização: {release.Tag} disponível, mas este build não é o exe publicado");
                if (manual) Notify($"Versão {release.Tag} disponível (build de desenvolvimento não se atualiza).", WinForms.ToolTipIcon.Info);
                return;
            }
            _updating = true;
            var title = $"Atualizando para {release.Tag}";
            Toast.ShowMessage(title, "Baixando… o overlay reinicia sozinho em seguida.", progress: 0);
            var progress = new Progress<double>(p => Toast.ShowMessage(title, $"Baixando… {p:P0}", progress: p));
            var exe = await Updater.DownloadAndSwapAsync(_cdnHttp, release, progress);
            Toast.ShowMessage(title, "Pronto. Reiniciando…", ToastWindow.Kind.Success, progress: 1);
            Updater.SavePending(new Updater.UpdateInfo(current.ToString(), release.Tag, release.Notes));
            Log.Info($"atualização: {current} → {release.Tag}, reiniciando");
            await Task.Delay(1200); // let the player read it
            _singleInstance?.ReleaseMutex();
            Updater.Restart(exe);
            Shutdown();
        }
        catch (Exception ex)
        {
            var wasDownloading = _updating;
            _updating = false;
            Log.Error("atualização", ex);
            if (manual || wasDownloading) Notify("Não foi possível atualizar: " + ex.Message + "\nO app continua funcionando na versão atual.", WinForms.ToolTipIcon.Warning);
        }
    }

    private static System.Drawing.Icon AppIcon()
    {
        try
        {
            var info = GetResourceStream(new Uri("pack://application:,,,/app.ico"));
            if (info is not null) return new System.Drawing.Icon(info.Stream);
        }
        catch (IOException) { }
        return System.Drawing.SystemIcons.Information;
    }

    private void CreateTray()
    {
        var menu = new WinForms.ContextMenuStrip();
        menu.Items.Add("Atualizar preços", null, async (_, _) => await RefreshPricesAsync(quiet: false));
        menu.Items.Add("Testar com o texto do clipboard", null, (_, _) => _router.PriceCurrentClipboard());
        menu.Items.Add("Calibrar inventário", null, (_, _) => _router.StartCalibration());
        menu.Items.Add(new WinForms.ToolStripSeparator());
        menu.Items.Add("Teclas de atalho…", null, (_, _) => OpenSettings());
        menu.Items.Add("Abrir configurações avançadas (requer reiniciar)", null, (_, _) => OpenPath(AppSettings.DefaultPath));
        menu.Items.Add("Abrir pasta de logs", null, (_, _) => OpenPath(Log.Directory));
        menu.Items.Add("Procurar atualização", null, async (_, _) => await CheckForUpdateAsync(manual: true));
        menu.Items.Add(new WinForms.ToolStripSeparator());
        menu.Items.Add("Sobre", null, (_, _) => MessageBox.Show(
            $"Poe2 Overlay pt-BR {Updater.Current}\n\nUma tecla = uma leitura:\n  {_settings.KeyboardHotkey}: item sob o mouse\n  {_settings.InventoryHotkey}: inventário inteiro (e a aba do baú, se aberta)\n  {_settings.ExpeditionHotkey}: recompensas do Expedition, do Ritual ou do War Spoils\n  {_settings.BulkFilterHotkey}: filtro para achar waystones e tablets bons na busca do baú\n\n" +
            "Preços: poe.ninja. Tradução pt→en: dados do Exiled Exchange 2 (MIT).\n\n" + AppSettings.Disclaimer,
            "Sobre", MessageBoxButton.OK, MessageBoxImage.Information));
        menu.Items.Add("Sair", null, (_, _) => Shutdown());

        _tray = new WinForms.NotifyIcon
        {
            Icon = AppIcon(),
            Text = "Poe2 Overlay",
            ContextMenuStrip = menu,
            Visible = true,
        };
        _tray.DoubleClick += (_, _) => OpenSettings();
    }

    private void SetTrayText(string text)
    {
        if (_tray is null) return;
        var t = "Poe2 Overlay · " + text;
        _tray.Text = t.Length > 127 ? t[..127] : t;
    }

    private ToastWindow? _toast;
    private DateTime _holdInfoUntil = DateTime.MinValue; // keeps "Atualizado ✓" on screen over routine notices
    private ToastWindow Toast => _toast ??= new ToastWindow();

    /// <summary>App messages go to our own notice: Windows balloons are often hidden while the game is in front.</summary>
    private void Notify(string text, WinForms.ToolTipIcon icon)
    {
        var kind = icon switch
        {
            WinForms.ToolTipIcon.Error or WinForms.ToolTipIcon.Warning => ToastWindow.Kind.Warning,
            _ => ToastWindow.Kind.Info,
        };
        if (kind == ToastWindow.Kind.Info && DateTime.UtcNow < _holdInfoUntil) return;
        var title = kind == ToastWindow.Kind.Warning ? "Poe2 Overlay · atenção" : "Poe2 Overlay";
        Dispatcher.BeginInvoke(() => Toast.ShowMessage(title, text, kind, duration: TimeSpan.FromSeconds(kind == ToastWindow.Kind.Warning ? 8 : 5)));
    }

    private static void OpenPath(string path)
    {
        if (Path.HasExtension(path)) { if (!File.Exists(path)) return; }
        else Directory.CreateDirectory(path);
        Process.Start(new ProcessStartInfo(path) { UseShellExecute = true });
    }

    protected override void OnExit(ExitEventArgs e)
    {
        _refreshTimer?.Stop();
        _mouseHook?.Dispose();
        _keyboardHook?.Dispose();
        if (_hotkeySource is not null)
        {
            foreach (var id in new[] { PriceHotkeyId, InventoryHotkeyId, ExpeditionHotkeyId, BulkFilterHotkeyId }) KeyboardHotkey.Unregister(_hotkeySource.Handle, id);
            _hotkeySource.Dispose();
        }
        if (_tray is not null) { _tray.Visible = false; _tray.Dispose(); }
        _prices?.Dispose();
        _cdnHttp?.Dispose();
        base.OnExit(e);
    }
}
