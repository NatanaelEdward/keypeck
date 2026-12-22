using System.Windows;
using System.Windows.Controls;
using System.Windows.Documents;
using System.Windows.Interop;
using System.Windows.Media;
using System.Windows.Shapes;
using VimiumDesktop.Core;
using VimiumDesktop.Native;

namespace VimiumDesktop;

internal readonly record struct OverlayBadge(string Label, int PrefixLength, PixelRect PhysicalRect, bool IsGrid);

internal sealed class OverlayWindow : Window
{
    private static readonly Brush BadgeBackground = new SolidColorBrush(Color.FromRgb(0xFF, 0xF7, 0x85));
    private static readonly Brush BadgeBorder = new SolidColorBrush(Color.FromRgb(0xE3, 0xBE, 0x23));
    private static readonly Brush TextBrush = new SolidColorBrush(Color.FromRgb(0x11, 0x11, 0x11));
    private static readonly Brush PrefixBrush = new SolidColorBrush(Color.FromRgb(0x7A, 0x60, 0x00));
    private static readonly Brush DimBrush = new SolidColorBrush(Color.FromArgb(0x24, 0x00, 0x00, 0x00));
    private static readonly Brush GridLineBrush = new SolidColorBrush(Color.FromArgb(0x80, 0xFF, 0xFF, 0xFF));
    private static readonly Typeface BadgeTypeface = new(new FontFamily("Segoe UI"), FontStyles.Normal, FontWeights.Bold, FontStretches.Normal);

    private readonly MonitorInfo _monitor;
    private readonly Canvas _canvas = new() { IsHitTestVisible = false, ClipToBounds = true };
    private IntPtr _hwnd;
    private bool _shown;

    public OverlayWindow(MonitorInfo monitor)
    {
        _monitor = monitor;
        WindowStyle = WindowStyle.None;
        AllowsTransparency = true;
        Background = Brushes.Transparent;
        Topmost = true;
        ShowInTaskbar = false;
        ShowActivated = false;
        Focusable = false;
        IsHitTestVisible = false;
        ResizeMode = ResizeMode.NoResize;
        WindowStartupLocation = WindowStartupLocation.Manual;
        Width = 100;
        Height = 100;
        Left = -32000;
        Top = -32000;
        Content = _canvas;
        SourceInitialized += OnSourceInitialized;
    }

    public void Render(IReadOnlyList<OverlayBadge> badges, IReadOnlyList<GridCell>? cells, bool dim)
    {
        EnsureShown();
        _canvas.Children.Clear();

        var dpi = VisualTreeHelper.GetDpi(this);
        var scaleX = dpi.DpiScaleX;
        var scaleY = dpi.DpiScaleY;
        var widthDip = _monitor.Bounds.Width / scaleX;
        var heightDip = _monitor.Bounds.Height / scaleY;

        double ToX(int x) => (x - _monitor.Bounds.X) / scaleX;
        double ToY(int y) => (y - _monitor.Bounds.Y) / scaleY;

        if (dim)
        {
            var dimRect = new Rectangle
            {
                Width = widthDip,
                Height = heightDip,
                Fill = DimBrush,
                IsHitTestVisible = false,
            };
            Canvas.SetLeft(dimRect, 0);
            Canvas.SetTop(dimRect, 0);
            _canvas.Children.Add(dimRect);
        }

        if (cells is { Count: > 0 })
        {
            var xs = new SortedSet<int>();
            var ys = new SortedSet<int>();
            foreach (var cell in cells)
            {
                xs.Add(cell.Bounds.X);
                xs.Add(cell.Bounds.Right);
                ys.Add(cell.Bounds.Y);
                ys.Add(cell.Bounds.Bottom);
            }

            foreach (var x in xs)
            {
                var line = new Line
                {
                    X1 = ToX(x),
                    X2 = ToX(x),
                    Y1 = 0,
                    Y2 = heightDip,
                    Stroke = GridLineBrush,
                    StrokeThickness = 1,
                };
                _canvas.Children.Add(line);
            }

            foreach (var y in ys)
            {
                var line = new Line
                {
                    X1 = 0,
                    X2 = widthDip,
                    Y1 = ToY(y),
                    Y2 = ToY(y),
                    Stroke = GridLineBrush,
                    StrokeThickness = 1,
                };
                _canvas.Children.Add(line);
            }
        }

        foreach (var badge in badges)
        {
            var border = CreateBadge(badge);
            Canvas.SetLeft(border, ToX(badge.PhysicalRect.X));
            Canvas.SetTop(border, ToY(badge.PhysicalRect.Y));
            _canvas.Children.Add(border);
        }
    }

    public void HideOverlay()
    {
        if (_shown)
        {
            Hide();
            _shown = false;
        }
    }

    private void EnsureShown()
    {
        if (!_shown)
        {
            Show();
            _shown = true;
        }

        if (_hwnd != IntPtr.Zero)
        {
            NativeMethods.SetWindowPos(
                _hwnd,
                NativeMethods.HWND_TOPMOST,
                _monitor.Bounds.X,
                _monitor.Bounds.Y,
                _monitor.Bounds.Width,
                _monitor.Bounds.Height,
                NativeMethods.SWP_NOACTIVATE | NativeMethods.SWP_SHOWWINDOW);
        }

        UpdateLayout();
    }

    private void OnSourceInitialized(object? sender, EventArgs e)
    {
        _hwnd = new WindowInteropHelper(this).Handle;
        var exStyle = NativeMethods.GetWindowLongPtr(_hwnd, NativeMethods.GWL_EXSTYLE).ToInt64();
        exStyle |= NativeMethods.WS_EX_TRANSPARENT
            | NativeMethods.WS_EX_NOACTIVATE
            | NativeMethods.WS_EX_TOOLWINDOW
            | NativeMethods.WS_EX_LAYERED;
        NativeMethods.SetWindowLongPtr(_hwnd, NativeMethods.GWL_EXSTYLE, new IntPtr(exStyle));
    }

    private static Border CreateBadge(OverlayBadge badge)
    {
        var text = new TextBlock
        {
            FontFamily = BadgeTypeface.FontFamily,
            FontSize = badge.IsGrid ? 13 : 12,
            FontWeight = FontWeights.Bold,
            Foreground = TextBrush,
            LineHeight = badge.IsGrid ? 16 : 14,
            LineStackingStrategy = LineStackingStrategy.BlockLineHeight,
        };

        for (var i = 0; i < badge.Label.Length; i++)
        {
            text.Inlines.Add(new Run(badge.Label[i].ToString())
            {
                Foreground = i < badge.PrefixLength ? PrefixBrush : TextBrush,
            });
        }

        return new Border
        {
            Background = BadgeBackground,
            BorderBrush = BadgeBorder,
            BorderThickness = new Thickness(1),
            CornerRadius = new CornerRadius(3),
            Padding = badge.IsGrid ? new Thickness(6, 2, 6, 2) : new Thickness(4, 1, 4, 1),
            Child = text,
            IsHitTestVisible = false,
        };
    }
}
