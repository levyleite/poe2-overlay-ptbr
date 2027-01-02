using System.Windows;
using System.Windows.Controls;
using System.Windows.Interop;
using System.Windows.Media;
using System.Windows.Media.Animation;
using System.Windows.Threading;
using Poe2Overlay.Core.Input;
using Poe2Overlay.Core.Native;
using Poe2Overlay.Domain.Items;
using Poe2Overlay.Features.PriceCheck;
using Poe2Overlay.Pricing;

namespace Poe2Overlay.App;

/// <summary>Click-through, non-activating price tooltip drawn next to the cursor. It only draws.</summary>
public partial class OverlayWindow : Window
{
    private const int CursorGapPx = 16;
    private const double ShadowMarginDip = 14; // Root's Margin in the XAML
    private readonly DispatcherTimer _hideTimer = new();

    public OverlayWindow()
    {
        InitializeComponent();
        _hideTimer.Tick += (_, _) => HideTooltip();
        SourceInitialized += (_, _) => WindowStyles.MakeOverlay(new WindowInteropHelper(this).Handle);
    }

    /// <summary>Cursor position (physical px) the tooltip was shown at; null when hidden. Read from the hook threads.</summary>
    public ScreenPoint? Anchor { get; private set; }

    /// <summary>Title colours close to the game's rarity colours.</summary>
    private static Brush RarityBrush(ItemRarity rarity) => rarity switch
    {
        ItemRarity.Unique => Frozen(0xD8, 0x8A, 0x45),
        ItemRarity.Rare => Frozen(0xF0, 0xE0, 0x6A),
        ItemRarity.Magic => Frozen(0x8C, 0x9C, 0xFF),
        ItemRarity.Gem => Frozen(0x3C, 0xC8, 0xBE),
        ItemRarity.Currency => Frozen(0xD8, 0xC9, 0xA3),
        ItemRarity.DivinationCard => Frozen(0x9A, 0xD0, 0xE8),
        _ => Frozen(0xE8, 0xC1, 0x70),
    };

    internal void ShowResult(PriceCheckResult r, ScreenPoint cursorPx, string footer, TimeSpan duration,
                             double exaltedPerDivine, ImageSource? itemIcon, ItemIcons? icons)
    {
        TitleText.Text = r.Title;
        TitleText.Foreground = RarityBrush(r.Rarity);
        EnglishText.Text = r.EnglishName ?? "";
        EnglishText.Visibility = string.IsNullOrEmpty(r.EnglishName) || r.EnglishName == r.Title ? Visibility.Collapsed : Visibility.Visible;
        SetIcon(itemIcon);

        var priced = r.Status == PriceCheckStatus.Priced && r.UnitDivine is not null;
        PriceGrid.Visibility = priced ? Visibility.Visible : Visibility.Collapsed;
        if (priced)
        {
            var unit = r.UnitDivine!.Value;
            UnitLabel.Text = r.PriceLabel ?? "UNIDADE";
            SetPrice(unit, exaltedPerDivine, UnitText, UnitIcon, UnitCurrency, icons);
            var hasStack = r.StackSize > 1;
            StackLabel.Visibility = StackRow.Visibility = hasStack ? Visibility.Visible : Visibility.Collapsed;
            if (hasStack)
            {
                StackLabel.Text = $"PILHA ×{r.StackSize}";
                SetPrice(unit * r.StackSize, exaltedPerDivine, StackText, StackIcon, StackCurrency, icons);
            }
        }

        ShowTablet(r.Map);
        DetailText.Text = r.Detail ?? "";
        DetailText.Visibility = string.IsNullOrEmpty(r.Detail) ? Visibility.Collapsed : Visibility.Visible;
        DetailText.Foreground = (Brush)FindResource(r.Status == PriceCheckStatus.Error ? "ErrorText" : "Muted");
        FooterText.Text = footer;

        var wasVisible = IsVisible;
        if (!wasVisible) { Opacity = 0; Show(); }
        UpdateLayout();
        PlaceNear(cursorPx);
        Anchor = cursorPx;
        if (!wasVisible) BeginAnimation(OpacityProperty, new DoubleAnimation(0, 1, TimeSpan.FromMilliseconds(110)));

        _hideTimer.Stop();
        _hideTimer.Interval = duration;
        _hideTimer.Start();
    }

    private void ShowTablet(MapRating? t)
    {
        TabletGrid.Children.Clear();
        TabletGrid.RowDefinitions.Clear();
        TabletGrid.Visibility = t is null ? Visibility.Collapsed : Visibility.Visible;
        if (t is null) return;

        Brush good = Frozen(0x8F, 0xD0, 0x7A), medium = Frozen(0xE8, 0xC1, 0x70), bad = Frozen(0xE5, 0x6F, 0x5C), faint = (Brush)FindResource("Muted");
        AddTabletRow("PERIGO", t.Danger switch { RatingLevel.High => "ALTO", RatingLevel.Medium => "MÉDIO", _ => "BAIXO" },
            t.Danger switch { RatingLevel.High => bad, RatingLevel.Medium => medium, _ => good }, t.DangerReasons);
        AddTabletRow(t.Waystone is null ? "MOEDAS" : "DROP", t.Loot switch { RatingLevel.High => "DROP ALTO", RatingLevel.Medium => "DROP MÉDIO", _ => "DROP BAIXO" },
            t.Loot switch { RatingLevel.High => good, RatingLevel.Medium => medium, _ => faint }, t.LootReasons);
        if (t.Waystone is { } w)
            AddTabletRow("WAYSTONES", $"+{w.DropChance}%", w.DropChance >= 100 ? good : w.DropChance >= 60 ? medium : faint, []);
        if (t.Waystone is null || t.SpecialReasons.Count > 0)
            AddTabletRow("DROP BOM", t.Special switch { RatingLevel.High => "ÓTIMO", RatingLevel.Medium => "TEM", _ => "NADA ESPECIAL" },
            t.Special switch { RatingLevel.High => good, RatingLevel.Medium => medium, _ => faint }, t.SpecialReasons);
        if (t.Gold is not null) AddTabletRow("OURO", t.Gold, medium, []);

        var notes = new List<string>();
        if (t.Others.Count > 0) notes.Add("Também: " + string.Join(" · ", t.Others));
        if (t.Waystone?.Revives is { } revives) notes.Add(revives == 0 ? "Sem revives: morreu, perdeu o mapa" : revives == 1 ? "1 revive" : $"{revives} revives");
        if (t.UsesLeft is { } uses and < TabletRater.FullUses) notes.Add($"Restam {uses} de {TabletRater.FullUses} usos: pode valer menos");
        if (t.Unknown > 0) notes.Add(t.Unknown == 1 ? "1 mod que não conheço ficou de fora" : $"{t.Unknown} mods que não conheço ficaram de fora");
        foreach (var note in notes) AddTabletText(note, 0, 2, new Thickness(0, 4, 0, 0));
    }

    private void AddTabletRow(string label, string level, Brush colour, IReadOnlyList<string> reasons)
    {
        var row = TabletGrid.RowDefinitions.Count;
        TabletGrid.RowDefinitions.Add(new RowDefinition { Height = GridLength.Auto });
        var name = new TextBlock
        {
            Text = label, FontSize = 10, FontWeight = FontWeights.SemiBold, Foreground = (Brush)FindResource("Faint"),
            VerticalAlignment = VerticalAlignment.Center, Margin = new Thickness(0, 3, 18, 0),
        };
        var value = new TextBlock
        {
            Text = level, FontSize = 13, FontWeight = FontWeights.SemiBold, Foreground = colour, Margin = new Thickness(0, 3, 0, 0),
        };
        Grid.SetRow(name, row);
        Grid.SetRow(value, row);
        Grid.SetColumn(value, 1);
        TabletGrid.Children.Add(name);
        TabletGrid.Children.Add(value);
        if (reasons.Count > 0) AddTabletText(string.Join(" · ", reasons), 1, 1, new Thickness(0, 0, 0, 2));
    }

    private void AddTabletText(string text, int column, int span, Thickness margin)
    {
        var row = TabletGrid.RowDefinitions.Count;
        TabletGrid.RowDefinitions.Add(new RowDefinition { Height = GridLength.Auto });
        var block = new TextBlock { Text = text, FontSize = 11, Foreground = (Brush)FindResource("Muted"), TextWrapping = TextWrapping.Wrap, Margin = margin };
        Grid.SetRow(block, row);
        Grid.SetColumn(block, column);
        Grid.SetColumnSpan(block, span);
        TabletGrid.Children.Add(block);
    }

    /// <summary>Late icon (e.g. a unique downloaded after the tooltip opened).</summary>
    internal void SetIcon(ImageSource? icon)
    {
        ItemIcon.Source = icon;
        ItemIcon.Visibility = icon is null ? Visibility.Collapsed : Visibility.Visible;
    }

    private static void SetPrice(double divine, double exPerDiv, System.Windows.Controls.TextBlock number,
                                 System.Windows.Controls.Image icon, System.Windows.Controls.TextBlock currencyText, ItemIcons? icons)
    {
        var (n, currency) = PriceFormatter.Split(divine, exPerDiv);
        number.Text = n;
        var img = icons?.Currency(currency);
        icon.Source = img;
        icon.Visibility = img is null ? Visibility.Collapsed : Visibility.Visible;
        currencyText.Text = img is null ? currency : "";
        currencyText.Visibility = img is null ? Visibility.Visible : Visibility.Collapsed;
    }

    public void HideTooltip()
    {
        _hideTimer.Stop();
        Anchor = null;
        BeginAnimation(OpacityProperty, null);
        if (IsVisible) Hide();
    }

    private void PlaceNear(ScreenPoint p)
    {
        var dpi = VisualTreeHelper.GetDpi(this);
        var marginPx = ShadowMarginDip * dpi.DpiScaleX;
        var wPx = ActualWidth * dpi.DpiScaleX;
        var hPx = ActualHeight * dpi.DpiScaleY;
        var area = System.Windows.Forms.Screen.FromPoint(new System.Drawing.Point(p.X, p.Y)).WorkingArea;

        // The visible panel (not the shadow margin) sits CursorGapPx away from the cursor.
        var x = p.X + CursorGapPx - marginPx;
        if (x + wPx - marginPx > area.Right) x = p.X - CursorGapPx - wPx + marginPx;
        var y = p.Y + CursorGapPx - marginPx;
        if (y + hPx - marginPx > area.Bottom) y = area.Bottom - hPx + marginPx;
        x = Math.Max(area.Left - marginPx, x);
        y = Math.Max(area.Top - marginPx, y);

        Left = x / dpi.DpiScaleX;
        Top = y / dpi.DpiScaleY;
    }

    private static SolidColorBrush Frozen(byte r, byte g, byte b)
    {
        var brush = new SolidColorBrush(Color.FromRgb(r, g, b));
        brush.Freeze();
        return brush;
    }
}
