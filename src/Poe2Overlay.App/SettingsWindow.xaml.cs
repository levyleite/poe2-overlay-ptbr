using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using Poe2Overlay.Core.Input;

namespace Poe2Overlay.App;

/// <summary>The hotkeys the user picked, as settings.json strings.</summary>
internal sealed record HotkeyChoice(string Price, string Inventory, string Expedition, string BulkFilter, string CloseKey, bool AutoUpdate);

/// <summary>Small window to rebind the hotkeys. Applying them (RegisterHotKey) is the app's job, through <c>apply</c>.</summary>
public partial class SettingsWindow : Window
{
    private static readonly HotkeyChoice Defaults = new("Ctrl+D", "Ctrl+Shift+D", "Ctrl+Shift+E", "Ctrl+G", "I", true);
    private readonly Func<HotkeyChoice, string?> _apply;
    private readonly Dictionary<Button, string> _values = new();
    private Button? _capturing;

    internal SettingsWindow(HotkeyChoice current, Func<HotkeyChoice, string?> apply)
    {
        InitializeComponent();
        _apply = apply;
        Load(current);
        foreach (var b in new[] { PriceKey, InventoryKey, ExpeditionKey, BulkFilterKey, CloseKey })
        {
            b.Click += (_, _) => StartCapture(b);
            b.PreviewKeyDown += OnKeyCapture;
            b.LostKeyboardFocus += (_, _) => { if (_capturing == b) StopCapture(); };
        }
        TitleBar.MouseLeftButtonDown += (_, e) => { if (e.ButtonState == MouseButtonState.Pressed) DragMove(); };
    }

    private void Load(HotkeyChoice c)
    {
        Set(PriceKey, c.Price);
        Set(InventoryKey, c.Inventory);
        Set(ExpeditionKey, c.Expedition);
        Set(BulkFilterKey, c.BulkFilter);
        Set(CloseKey, c.CloseKey);
        AutoUpdateBox.IsChecked = c.AutoUpdate;
    }

    private void Set(Button b, string value)
    {
        _values[b] = value;
        b.Content = string.IsNullOrEmpty(value) ? "(nenhuma)" : value;
    }

    private void StartCapture(Button b)
    {
        StopCapture();
        _capturing = b;
        b.Content = (string)b.Tag == "single" ? "aperte uma tecla…" : "aperte a combinação…";
        b.Focus();
        ShowError(null);
    }

    private void StopCapture()
    {
        if (_capturing is null) return;
        var b = _capturing;
        _capturing = null;
        Set(b, _values[b]);
    }

    private void OnKeyCapture(object sender, KeyEventArgs e)
    {
        if (sender is not Button b || _capturing != b) return;
        e.Handled = true;
        var key = e.Key == Key.System ? e.SystemKey : e.Key;
        if (key == Key.Escape) { StopCapture(); return; }
        if (key is Key.LeftCtrl or Key.RightCtrl or Key.LeftShift or Key.RightShift or Key.LeftAlt or Key.RightAlt or Key.LWin or Key.RWin)
            return; // wait for the main key

        var name = KeyName(key);
        if (name is null) { ShowError("Use uma letra, um número ou F1–F24."); return; }

        if ((string)b.Tag == "single")
        {
            if (Keyboard.Modifiers != ModifierKeys.None) { ShowError("Para fechar, use uma tecla só (sem Ctrl/Alt/Shift)."); return; }
            _capturing = null;
            Set(b, name);
            return;
        }

        var mods = Keyboard.Modifiers;
        var isFunctionKey = key is >= Key.F1 and <= Key.F24;
        if (!isFunctionKey && (mods & (ModifierKeys.Control | ModifierKeys.Alt)) == 0)
        {
            // a bare letter would be swallowed from the game (RegisterHotKey) and break typing in chat
            ShowError("Letras e números precisam de Ctrl ou Alt junto (ex.: Ctrl+D). F1–F24 podem ir sozinhas.");
            return;
        }
        var text = string.Join("+", new[]
        {
            (mods & ModifierKeys.Control) != 0 ? "Ctrl" : null,
            (mods & ModifierKeys.Alt) != 0 ? "Alt" : null,
            (mods & ModifierKeys.Shift) != 0 ? "Shift" : null,
            name,
        }.Where(p => p is not null));
        if (text.Equals("Ctrl+C", StringComparison.OrdinalIgnoreCase) || text.Equals("Ctrl+Alt+C", StringComparison.OrdinalIgnoreCase))
        {
            ShowError($"{text} é a tecla do jogo que o overlay usa para copiar o item. Escolha outra.");
            return;
        }
        _capturing = null;
        Set(b, text);
    }

    private static string? KeyName(Key key)
    {
        if (key is >= Key.A and <= Key.Z) return key.ToString();
        if (key is >= Key.D0 and <= Key.D9) return ((int)(key - Key.D0)).ToString();
        if (key is >= Key.NumPad0 and <= Key.NumPad9) return ((int)(key - Key.NumPad0)).ToString();
        if (key is >= Key.F1 and <= Key.F24) return key.ToString();
        return null;
    }

    private void OnSave(object sender, RoutedEventArgs e)
    {
        StopCapture();
        var choice = new HotkeyChoice(_values[PriceKey], _values[InventoryKey], _values[ExpeditionKey], _values[BulkFilterKey], _values[CloseKey],
                                      AutoUpdateBox.IsChecked == true);
        var combos = new[] { choice.Price, choice.Inventory, choice.Expedition, choice.BulkFilter }.Where(s => s.Length > 0).ToList();
        if (combos.Distinct(StringComparer.OrdinalIgnoreCase).Count() != combos.Count) { ShowError("Duas funções estão com a mesma tecla."); return; }
        foreach (var c in combos)
            if (!KeyboardHotkey.TryParse(c, out _)) { ShowError($"Tecla inválida: {c}"); return; }

        var error = _apply(choice);
        if (error is not null) { ShowError(error); return; }
        Close();
    }

    private void OnDefaults(object sender, RoutedEventArgs e)
    {
        StopCapture();
        Load(Defaults);
        ShowError(null);
    }

    private void OnCancel(object sender, RoutedEventArgs e) => Close();

    private void ShowError(string? text)
    {
        ErrorText.Text = text ?? "";
        ErrorText.Visibility = text is null ? Visibility.Collapsed : Visibility.Visible;
    }
}
