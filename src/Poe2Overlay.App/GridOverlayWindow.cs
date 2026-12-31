using System.Windows;
using System.Windows.Controls;
using System.Windows.Documents;
using System.Windows.Interop;
using System.Windows.Media;
using System.Windows.Media.Animation;
using System.Windows.Media.Effects;
using System.Windows.Shapes;
using System.Windows.Threading;
using Poe2Overlay.Core.Native;
using Poe2Overlay.Pricing;
using Poe2Overlay.Vision;

namespace Poe2Overlay.App;

/// <summary>Click-through layer that writes a price on top of each recognized inventory cell. It only draws.</summary>
public sealed class GridOverlayWindow : Window
{
    private const double HeaderHeightDip = 40;
    private readonly Canvas _canvas = new();
    private readonly DispatcherTimer _hideTimer = new();
    private volatile bool _showing;

    private static readonly Brush PillBg = Freeze(new SolidColorBrush(Color.FromArgb(0xE6, 0x12, 0x0F, 0x0C)));
    private static readonly Brush CheapText = Freeze(new SolidColorBrush(Color.FromRgb(0xBF, 0xB8, 0xAE)));
    private static readonly Brush GoodText = Freeze(new SolidColorBrush(Color.FromRgb(0xE8, 0xC1, 0x70)));
    private static readonly Brush GreatText = Freeze(new SolidColorBrush(Color.FromRgb(0xFF, 0xD9, 0x8A)));
    private static readonly Brush CheapEdge = Freeze(new SolidColorBrush(Color.FromArgb(0x55, 0x8A, 0x80, 0x72)));
    private static readonly Brush GoodEdge = Freeze(new SolidColorBrush(Color.FromArgb(0x99, 0xB0, 0x8A, 0x55)));
    private static readonly Brush GreatEdge = Freeze(new SolidColorBrush(Color.FromRgb(0xFF, 0xC8, 0x5A)));
    private static readonly Brush CellOutline = Freeze(new SolidColorBrush(Color.FromArgb(0x50, 0xE8, 0xC1, 0x70)));
    private static readonly Brush GreatCell = Freeze(new SolidColorBrush(Color.FromArgb(0x26, 0xFF, 0xC8, 0x5A)));

    public GridOverlayWindow()
    {
        WindowStyle = WindowStyle.None;
        AllowsTransparency = true;
        Background = Brushes.Transparent;
        ResizeMode = ResizeMode.NoResize;
        ShowInTaskbar = false;
        ShowActivated = false;
        Topmost = true;
        Focusable = false;
        IsHitTestVisible = false;
        UseLayoutRounding = true;
        WindowStartupLocation = WindowStartupLocation.Manual;
        TextOptions.SetTextFormattingMode(this, TextFormattingMode.Display);
        Content = _canvas;
        _hideTimer.Tick += (_, _) => HideOverlay();
        SourceInitialized += (_, _) => WindowStyles.MakeOverlay(new WindowInteropHelper(this).Handle);
    }

    /// <summary>Safe to read from any thread (the keyboard hook checks it).</summary>
    public bool IsShowing => _showing;

    /// <param name="pickBest">Pick-one windows (Ritual Favours, War Spoils): only the best price is highlighted, and the header names it.</param>
    /// <param name="headerBelow">For panels where the game shows something above the grid (tribute, stash tabs).</param>
    internal void ShowValuation(GridSpec grid, InventoryValuation valuation, TimeSpan duration, double exaltedPerDivine,
                                ItemIcons? icons, string closeHint, string title = "Inventário", bool headerBelow = false, bool pickBest = false)
    {
        var gridTop = headerBelow ? 0 : HeaderHeightDip;
        var bounds = grid.Bounds;
        var wasVisible = IsVisible;
        if (!wasVisible) { Opacity = 0; Left = -10000; Top = -10000; Width = 10; Height = 10; Show(); }
        var dpi = VisualTreeHelper.GetDpi(this);
        double Dx(double px) => px / dpi.DpiScaleX;
        double Dy(double px) => px / dpi.DpiScaleY;

        var ranked = valuation.Labels.Where(l => l.TotalDivine > 0).OrderByDescending(l => l.TotalDivine).ToList();
        var header = Header(valuation, exaltedPerDivine, icons, closeHint, title, pickBest, ranked.FirstOrDefault());
        _canvas.Children.Clear();
        _canvas.Children.Add(header); // in the window first: it changes how text is measured
        header.Measure(new Size(double.PositiveInfinity, double.PositiveInfinity));
        // a small grid (War Spoils) is narrower than its header: widen the window evenly on both sides
        var pad = Math.Max(0, Math.Ceiling((header.DesiredSize.Width - Dx(bounds.Width)) / 2));

        Left = Dx(bounds.X) - pad;
        Top = Dy(bounds.Y) - gridTop;
        Width = Dx(bounds.Width) + 2 * pad;
        Height = Dy(bounds.Height) + HeaderHeightDip;

        var highlighted = (pickBest ? ranked.Where(l => l.TotalDivine >= ranked[0].TotalDivine) : InventoryPricer.TopItems(valuation.Labels, 3))
                          .Select(l => (l.Column, l.Row)).ToHashSet();
        foreach (var label in valuation.Labels)
        {
            var cell = grid.CellOnScreen(label.Column, label.Row, label.Width, label.Height);
            var great = highlighted.Contains((label.Column, label.Row));
            var good = label.TotalDivine * exaltedPerDivine >= 1; // worth at least ~1 Exalted

            // faint frame on recognized cells, warm fill on the most valuable ones
            var outline = new Rectangle
            {
                Width = Dx(cell.Width) - 2, Height = Dy(cell.Height) - 2, RadiusX = 2, RadiusY = 2,
                Stroke = great ? GreatEdge : CellOutline, StrokeThickness = great ? 1.2 : 0.8,
                Fill = great ? GreatCell : Brushes.Transparent,
            };
            Canvas.SetLeft(outline, pad + Dx(cell.X - bounds.X) + 1);
            Canvas.SetTop(outline, gridTop + Dy(cell.Y - bounds.Y) + 1);
            _canvas.Children.Add(outline);

            var pill = Pill(label, exaltedPerDivine, icons, Dy(cell.Height / (double)label.Height), great, good);
            pill.Measure(new Size(double.PositiveInfinity, double.PositiveInfinity));
            var w = pill.DesiredSize.Width;
            Canvas.SetLeft(pill, pad + Dx(cell.X - bounds.X) + (Dx(cell.Width) - w) / 2);
            Canvas.SetTop(pill, gridTop + Dy(cell.Y - bounds.Y) + Dy(cell.Height) - pill.DesiredSize.Height - 2);
            _canvas.Children.Add(pill);
        }

        Canvas.SetLeft(header, 0);
        Canvas.SetTop(header, headerBelow ? Dy(bounds.Height) + 4 : 2);

        _showing = true;
        if (!wasVisible) BeginAnimation(OpacityProperty, new DoubleAnimation(0, 1, TimeSpan.FromMilliseconds(140)));
        _hideTimer.Stop();
        _hideTimer.Interval = duration;
        _hideTimer.Start();
    }

    private static Border Pill(CellLabel label, double exPerDiv, ItemIcons? icons, double cellHeight, bool great, bool good)
    {
        var (number, currency) = PriceFormatter.Split(label.TotalDivine, exPerDiv);
        var size = Math.Clamp(cellHeight * 0.22, 9.5, 13);
        var row = new StackPanel { Orientation = Orientation.Horizontal };
        row.Children.Add(new TextBlock
        {
            Text = number + (label.Ambiguous ? "+" : ""),
            FontFamily = new FontFamily("Bahnschrift, Segoe UI"),
            FontSize = size,
            FontWeight = FontWeights.SemiBold,
            Foreground = great ? GreatText : good ? GoodText : CheapText,
            VerticalAlignment = VerticalAlignment.Center,
        });
        var icon = icons?.Currency(currency);
        if (icon is not null)
            row.Children.Add(new Image { Source = icon, Width = size + 3, Height = size + 3, Margin = new Thickness(2, 0, 0, 0), VerticalAlignment = VerticalAlignment.Center });
        else
            row.Children.Add(new TextBlock { Text = " " + currency, FontSize = size - 1.5, Foreground = CheapText, VerticalAlignment = VerticalAlignment.Center });

        var pill = new Border
        {
            Background = PillBg,
            BorderBrush = great ? GreatEdge : good ? GoodEdge : CheapEdge,
            BorderThickness = new Thickness(great ? 1.2 : 0.8),
            CornerRadius = new CornerRadius(8),
            Padding = new Thickness(5, 0, 4, 1),
            Child = row,
        };
        if (great) pill.Effect = new DropShadowEffect { Color = Color.FromRgb(0xFF, 0xB8, 0x40), BlurRadius = 8, ShadowDepth = 0, Opacity = 0.85 };
        return pill;
    }

    private static Border Header(InventoryValuation v, double exPerDiv, ItemIcons? icons, string closeHint, string title, bool pickBest, CellLabel? best)
    {
        var (number, currency) = PriceFormatter.Split(pickBest ? best?.TotalDivine ?? 0 : v.TotalDivine, exPerDiv);
        var row = new StackPanel { Orientation = Orientation.Horizontal, VerticalAlignment = VerticalAlignment.Center };
        row.Children.Add(new TextBlock
        {
            Text = title,
            FontFamily = new FontFamily("Palatino Linotype, Constantia, Georgia"),
            FontSize = 15, FontWeight = FontWeights.SemiBold, Foreground = GoodText,
            VerticalAlignment = VerticalAlignment.Center, Margin = new Thickness(0, 0, 12, 0),
        });
        if (pickBest)
            row.Children.Add(new TextBlock
            {
                Text = best is null ? "nenhum item com preço" : $"melhor: {best.LocalName}",
                FontSize = 13, Foreground = GoodText, VerticalAlignment = VerticalAlignment.Center, Margin = new Thickness(0, 0, 10, 0),
            });
        if (!pickBest || best is not null) AddPrice(row, number, currency, icons);
        row.Children.Add(new TextBlock
        {
            FontSize = 11, Foreground = CheapText, VerticalAlignment = VerticalAlignment.Center, Margin = new Thickness(14, 1, 0, 0),
            Inlines =
            {
                new Run($"{v.Labels.Count} {(pickBest ? "com preço" : "itens")}"),
                new Run(pickBest ? v.UniquesWithoutPrice > 0 ? $"  ·  {v.UniquesWithoutPrice} {(v.UniquesWithoutPrice == 1 ? "único" : "únicos")} sem preço" : ""
                        : v.Unrecognized > 0 ? $"  ·  {v.Unrecognized} sem preço" : ""),
                new Run($"  ·  {closeHint} fecha") { Foreground = new SolidColorBrush(Color.FromRgb(0x6E, 0x67, 0x5E)) },
            },
        });

        var frame = new Border
        {
            CornerRadius = new CornerRadius(4),
            Padding = new Thickness(1),
            Background = new LinearGradientBrush(Color.FromRgb(0xB0, 0x8A, 0x55), Color.FromRgb(0x5E, 0x45, 0x26), 45),
            Effect = new DropShadowEffect { BlurRadius = 10, ShadowDepth = 2, Opacity = 0.7 },
            Child = new Border
            {
                CornerRadius = new CornerRadius(3),
                Padding = new Thickness(10, 3, 12, 4),
                Background = new LinearGradientBrush(Color.FromArgb(0xF5, 0x1A, 0x16, 0x12), Color.FromArgb(0xF5, 0x0D, 0x0B, 0x09), 90),
                Child = row,
            },
        };
        return frame;
    }

    private static void AddPrice(StackPanel row, string number, string currency, ItemIcons? icons)
    {
        row.Children.Add(new TextBlock
        {
            Text = number, FontFamily = new FontFamily("Bahnschrift, Segoe UI"), FontSize = 18, FontWeight = FontWeights.SemiBold,
            Foreground = GreatText, VerticalAlignment = VerticalAlignment.Center,
        });
        var icon = icons?.Currency(currency);
        if (icon is not null)
            row.Children.Add(new Image { Source = icon, Width = 22, Height = 22, Margin = new Thickness(4, 0, 0, 0), VerticalAlignment = VerticalAlignment.Center });
        else
            row.Children.Add(new TextBlock { Text = " " + currency, FontSize = 13, Foreground = CheapText, VerticalAlignment = VerticalAlignment.Center });
    }

    public void HideOverlay()
    {
        _showing = false;
        _hideTimer.Stop();
        BeginAnimation(OpacityProperty, null);
        if (IsVisible) Hide();
    }

    private static Brush Freeze(Brush b) { b.Freeze(); return b; }
}
