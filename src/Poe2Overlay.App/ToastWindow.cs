using System.Windows;
using System.Windows.Controls;
using System.Windows.Interop;
using System.Windows.Media;
using System.Windows.Media.Animation;
using System.Windows.Media.Effects;
using System.Windows.Media.Imaging;
using System.Windows.Threading;
using Poe2Overlay.Core.Native;

namespace Poe2Overlay.App;

/// <summary>
/// Our own notice at the top of the screen, in the overlay style. Windows balloons are often hidden while a game is
/// in front (focus assist), so app messages and the update progress go here. Click-through, never takes focus.
/// </summary>
public sealed class ToastWindow : Window
{
    private readonly TextBlock _title = new() { FontFamily = new FontFamily("Palatino Linotype, Constantia, Georgia"), FontSize = 15, FontWeight = FontWeights.SemiBold };
    private readonly TextBlock _body = new() { FontSize = 12, TextWrapping = TextWrapping.Wrap, Margin = new Thickness(0, 3, 0, 0) };
    private readonly ProgressBar _bar = new() { Height = 4, Minimum = 0, Maximum = 1, Margin = new Thickness(0, 8, 0, 0), BorderThickness = new Thickness(0) };
    private readonly DispatcherTimer _hideTimer = new();

    private static readonly Brush Gold = Frozen(0xE8, 0xC1, 0x70);
    private static readonly Brush Green = Frozen(0x8F, 0xD1, 0x7C);
    private static readonly Brush Red = Frozen(0xE5, 0x8A, 0x78);
    private static readonly Brush BodyText = Frozen(0xD8, 0xD0, 0xC4);

    public enum Kind { Info, Success, Warning }

    public ToastWindow()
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
        SizeToContent = SizeToContent.WidthAndHeight;
        WindowStartupLocation = WindowStartupLocation.Manual;
        UseLayoutRounding = true;
        TextOptions.SetTextFormattingMode(this, TextFormattingMode.Display);
        FontFamily = new FontFamily("Segoe UI");

        _body.Foreground = BodyText;
        _bar.Foreground = Gold;
        _bar.Background = new SolidColorBrush(Color.FromArgb(0x40, 0xFF, 0xFF, 0xFF));

        var icon = new Image { Width = 30, Height = 30, Margin = new Thickness(0, 0, 12, 0), VerticalAlignment = VerticalAlignment.Top };
        try { icon.Source = new BitmapImage(new Uri("pack://application:,,,/app.ico")); } catch (IOException) { }
        var text = new StackPanel { Width = 320 };
        text.Children.Add(_title);
        text.Children.Add(_body);
        text.Children.Add(_bar);
        var row = new StackPanel { Orientation = Orientation.Horizontal };
        row.Children.Add(icon);
        row.Children.Add(text);

        Content = new Border
        {
            Margin = new Thickness(14),
            CornerRadius = new CornerRadius(5),
            Padding = new Thickness(1),
            Background = new LinearGradientBrush(Color.FromRgb(0xB0, 0x8A, 0x55), Color.FromRgb(0x5E, 0x45, 0x26), 45),
            Effect = new DropShadowEffect { BlurRadius = 16, ShadowDepth = 3, Opacity = 0.75 },
            Child = new Border
            {
                CornerRadius = new CornerRadius(4),
                Padding = new Thickness(14, 10, 16, 12),
                Background = new LinearGradientBrush(Color.FromArgb(0xF5, 0x1A, 0x16, 0x12), Color.FromArgb(0xF5, 0x0D, 0x0B, 0x09), 90),
                Child = row,
            },
        };
        _hideTimer.Tick += (_, _) => FadeOut();
        SourceInitialized += (_, _) => WindowStyles.MakeOverlay(new WindowInteropHelper(this).Handle);
    }

    /// <summary>Shows (or updates) the notice. progress: null = no bar, 0..1 = determinate. duration null = stays.</summary>
    public void ShowMessage(string title, string body, Kind kind = Kind.Info, double? progress = null, TimeSpan? duration = null)
    {
        _title.Text = title;
        _title.Foreground = kind switch { Kind.Success => Green, Kind.Warning => Red, _ => Gold };
        _body.Text = body;
        _body.Visibility = string.IsNullOrWhiteSpace(body) ? Visibility.Collapsed : Visibility.Visible;
        _bar.Visibility = progress is null ? Visibility.Collapsed : Visibility.Visible;
        if (progress is { } p) _bar.Value = Math.Clamp(p, 0, 1);

        var wasVisible = IsVisible;
        if (!wasVisible) { Opacity = 0; Left = -10000; Top = -10000; Show(); }
        UpdateLayout();
        var area = SystemParameters.WorkArea;
        Left = area.Left + (area.Width - ActualWidth) / 2;
        Top = area.Top + 8;
        BeginAnimation(OpacityProperty, new DoubleAnimation(Opacity, 1, TimeSpan.FromMilliseconds(150)));

        _hideTimer.Stop();
        if (duration is { } d) { _hideTimer.Interval = d; _hideTimer.Start(); }
    }

    private void FadeOut()
    {
        _hideTimer.Stop();
        var fade = new DoubleAnimation(Opacity, 0, TimeSpan.FromMilliseconds(250));
        fade.Completed += (_, _) => { if (Opacity <= 0.01) Hide(); };
        BeginAnimation(OpacityProperty, fade);
    }

    private static SolidColorBrush Frozen(byte r, byte g, byte b)
    {
        var brush = new SolidColorBrush(Color.FromRgb(r, g, b));
        brush.Freeze();
        return brush;
    }
}
