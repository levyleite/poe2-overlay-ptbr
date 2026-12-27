using System.Windows;
using System.Windows.Controls;
using System.Windows.Interop;
using System.Windows.Media;
using System.Windows.Media.Animation;
using System.Windows.Media.Effects;
using System.Windows.Threading;
using Poe2Overlay.Core.Capture;
using Poe2Overlay.Core.Native;
using Poe2Overlay.Pricing;
using Poe2Overlay.Vision;

namespace Poe2Overlay.App;

/// <summary>Click-through column of prices drawn just right of the Runeshape panel, one per reward line. It only draws.</summary>
public sealed class ExpeditionOverlayWindow : Window
{
    private const double ColumnWidthDip = 190;
    private readonly Canvas _canvas = new();
    private readonly DispatcherTimer _hideTimer = new();
    private volatile bool _showing;

    private static readonly Brush PillBg = Freeze(new SolidColorBrush(Color.FromArgb(0xEC, 0x12, 0x0F, 0x0C)));
    private static readonly Brush Text = Freeze(new SolidColorBrush(Color.FromRgb(0xE2, 0xDA, 0xCE)));
    private static readonly Brush Muted = Freeze(new SolidColorBrush(Color.FromRgb(0x9C, 0x95, 0x8B)));
    private static readonly Brush Gold = Freeze(new SolidColorBrush(Color.FromRgb(0xFF, 0xD9, 0x8A)));
    private static readonly Brush Edge = Freeze(new SolidColorBrush(Color.FromArgb(0x99, 0xB0, 0x8A, 0x55)));
    private static readonly Brush BestEdge = Freeze(new SolidColorBrush(Color.FromRgb(0xFF, 0xC8, 0x5A)));

    public ExpeditionOverlayWindow()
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

    public bool IsShowing => _showing;

    internal void ShowLines(PixelRect region, IReadOnlyList<RuneshapeLine> lines, double exPerDiv, ItemIcons? icons, TimeSpan duration,
                            IReadOnlySet<string>? searching = null)
    {
        var wasVisible = IsVisible;
        if (!wasVisible) { Opacity = 0; Left = -10000; Top = -10000; Width = 10; Height = 10; Show(); }
        var dpi = VisualTreeHelper.GetDpi(this);
        double Dy(double px) => px / dpi.DpiScaleY;

        Left = (region.Right + 6) / dpi.DpiScaleX;
        Top = Dy(region.Y);
        Width = ColumnWidthDip;
        Height = Dy(region.Height);

        _canvas.Children.Clear();
        if (lines.Count == 0)
        {
            var empty = Pill(new TextBlock { Text = "Nenhuma recompensa lida. O painel Runeshape está aberto?", Foreground = Muted, FontSize = 11, TextWrapping = TextWrapping.Wrap, Width = ColumnWidthDip - 16 }, false);
            Canvas.SetTop(empty, 4);
            _canvas.Children.Add(empty);
        }
        foreach (var line in lines)
        {
            var row = new StackPanel { Orientation = Orientation.Horizontal };
            if ((line.UnknownQuantity ? line.UnitDivine : line.TotalDivine) is { } total)
            {
                var (n, cur) = PriceFormatter.Split(total, exPerDiv);
                if (line.IsBest)
                    row.Children.Add(new TextBlock { Text = "★ ", Foreground = Gold, FontSize = 13, VerticalAlignment = VerticalAlignment.Center });
                row.Children.Add(new TextBlock
                {
                    Text = (line.IsGem ? "~" : "") + n, FontFamily = new FontFamily("Bahnschrift, Segoe UI"), FontSize = 15, FontWeight = FontWeights.SemiBold,
                    Foreground = line.IsBest ? Gold : Text, VerticalAlignment = VerticalAlignment.Center,
                });
                var icon = icons?.Currency(cur);
                if (icon is not null)
                    row.Children.Add(new Image { Source = icon, Width = 18, Height = 18, Margin = new Thickness(3, 0, 0, 0), VerticalAlignment = VerticalAlignment.Center });
                else
                    row.Children.Add(new TextBlock { Text = " " + cur, Foreground = Muted, FontSize = 12, VerticalAlignment = VerticalAlignment.Center });
                if (line.UnknownQuantity)
                    row.Children.Add(new TextBlock { Text = "  cada", Foreground = Muted, FontSize = 10.5, VerticalAlignment = VerticalAlignment.Center });
                if (line.Quantity > 1 && line.UnitDivine is { } unit)
                    row.Children.Add(new TextBlock
                    {
                        Text = $"  ({line.Quantity}× {PriceFormatter.Format(unit, exPerDiv)})", Foreground = Muted, FontSize = 10.5,
                        VerticalAlignment = VerticalAlignment.Center,
                    });
            }
            else
            {
                row.Children.Add(new TextBlock { Text = line.Name is null ? "não reconhecido" : searching?.Contains(line.Name) == true ? "buscando…" : "sem preço", Foreground = Muted, FontSize = 11.5, FontStyle = FontStyles.Italic });
            }

            var pill = Pill(row, line.IsBest);
            pill.Measure(new Size(double.PositiveInfinity, double.PositiveInfinity));
            var mid = Dy((line.Top + line.Bottom) / 2.0);
            Canvas.SetLeft(pill, 0);
            Canvas.SetTop(pill, Math.Max(0, mid - pill.DesiredSize.Height / 2));
            _canvas.Children.Add(pill);
        }

        _showing = true;
        if (!wasVisible) BeginAnimation(OpacityProperty, new DoubleAnimation(0, 1, TimeSpan.FromMilliseconds(130)));
        _hideTimer.Stop();
        _hideTimer.Interval = duration;
        _hideTimer.Start();
    }

    private static Border Pill(UIElement child, bool best)
    {
        var pill = new Border
        {
            Background = PillBg,
            BorderBrush = best ? BestEdge : Edge,
            BorderThickness = new Thickness(best ? 1.3 : 0.9),
            CornerRadius = new CornerRadius(10),
            Padding = new Thickness(8, 2, 9, 3),
            Child = child,
        };
        pill.Effect = best
            ? new DropShadowEffect { Color = Color.FromRgb(0xFF, 0xB8, 0x40), BlurRadius = 10, ShadowDepth = 0, Opacity = 0.9 }
            : new DropShadowEffect { BlurRadius = 6, ShadowDepth = 1, Opacity = 0.6 };
        return pill;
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
