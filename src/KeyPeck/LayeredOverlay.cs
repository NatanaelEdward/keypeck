using System.Drawing;
using System.Drawing.Drawing2D;
using System.Drawing.Imaging;
using System.Drawing.Text;
using System.Runtime.InteropServices;
using KeyPeck.Core;
using KeyPeck.Native;

namespace KeyPeck;

internal readonly record struct OverlayBadge(string Label, int PrefixLength, PixelRect PhysicalRect, bool IsGrid);

internal sealed class LayeredOverlay : IDisposable
{
    private const string ClassName = "KeyPeckOverlay";
    private const uint WsExLayered = (uint)NativeMethods.WS_EX_LAYERED;
    private const uint WsExTransparent = (uint)NativeMethods.WS_EX_TRANSPARENT;
    private const uint WsExNoActivate = (uint)NativeMethods.WS_EX_NOACTIVATE;
    private const uint WsExToolWindow = (uint)NativeMethods.WS_EX_TOOLWINDOW;
    private const uint WsExTopMost = NativeMethods.WS_EX_TOPMOST;
    private const int MaNoActivate = 3;
    private const int HtTransparent = -1;
    private const uint DibRgbColors = 0;

    private static readonly NativeMethods.WndProc WindowProc = OverlayWndProc;
    private static readonly StringFormat BadgeFormat = CreateBadgeFormat();
    private static bool _classRegistered;

    private IntPtr _hwnd;
    private Bitmap? _bitmap;
    private Graphics? _graphics;
    private IntPtr _memoryDc;
    private IntPtr _hBitmap;
    private IntPtr _oldBitmap;
    private int _surfaceWidth;
    private int _surfaceHeight;
    private Font? _hintFont;
    private Font? _gridFont;
    private readonly Dictionary<(bool IsGrid, int HalfPixels), Font> _fittedFonts = new();
    private Pen? _borderPen;
    private float _fontScaleX;
    private float _fontScaleY;
    private float _borderScale;
    private OverlayPalette? _palette;
    private Brush? _badgeBackground;
    private Brush? _badgeText;
    private Brush? _badgePrefix;
    private Brush? _dimBrush;
    private bool _shown;
    private PixelRect _windowBounds;

    public bool IsValid { get; private set; }

    public LayeredOverlay()
    {
        EnsureClassRegistered();
        var exStyle = WsExLayered | WsExTransparent | WsExNoActivate | WsExToolWindow | WsExTopMost;
        _hwnd = NativeMethods.CreateWindowExW(
            exStyle,
            ClassName,
            string.Empty,
            NativeMethods.WS_POPUP,
            0,
            0,
            0,
            0,
            IntPtr.Zero,
            IntPtr.Zero,
            NativeMethods.GetModuleHandleW(null),
            IntPtr.Zero);
        IsValid = _hwnd != IntPtr.Zero;
    }

    public bool TryRender(
        PixelRect windowBounds,
        IReadOnlyList<OverlayBadge> badges,
        IReadOnlyList<GridCell>? cells,
        bool dim,
        double scaleX,
        double scaleY,
        NudgeHud? hud = null,
        double badgeScale = 1.0,
        OverlayPalette? palette = null,
        PixelRect? crosshairBounds = null)
    {
        if (!IsValid
            || _hwnd == IntPtr.Zero
            || windowBounds.Width <= 0
            || windowBounds.Height <= 0
            || !EnsureSurface(windowBounds.Width, windowBounds.Height))
        {
            return false;
        }

        try
        {
            var normalizedBadgeScale = OverlayMetrics.NormalizeBadgeScale(badgeScale);
            EnsurePalette(palette ?? OverlayTheme.Default);
            var started = System.Diagnostics.Stopwatch.GetTimestamp();
            var graphics = _graphics!;
            graphics.SmoothingMode = SmoothingMode.AntiAlias;
            graphics.TextRenderingHint = TextRenderingHint.AntiAliasGridFit;
            graphics.Clear(Color.Transparent);

            if (dim)
            {
                graphics.FillRectangle(_dimBrush!, 0, 0, windowBounds.Width, windowBounds.Height);
            }

            PixelRect? cellBounds = null;
            if (cells is { Count: > 0 })
            {
                cellBounds = GetCellBounds(cells);
                DrawGridLines(graphics, cells, cellBounds.Value, windowBounds, scaleX, normalizedBadgeScale);
            }

            if (badges.Count > 0 || hud != null)
            {
                EnsureFonts(scaleX, scaleY, normalizedBadgeScale);
            }

            foreach (var badge in badges)
            {
                DrawBadge(
                    graphics,
                    badge,
                    windowBounds,
                    badge.IsGrid ? _gridFont! : _hintFont!,
                    _borderPen!,
                    BadgeFormat,
                    scaleX,
                    scaleY,
                    normalizedBadgeScale);
            }

            if (hud is { } nudgeHud)
            {
                if ((crosshairBounds ?? cellBounds) is { } selectedCellBounds)
                {
                    DrawCrosshair(graphics, nudgeHud, selectedCellBounds, windowBounds, scaleX, normalizedBadgeScale);
                }

                DrawBadge(
                    graphics,
                    new OverlayBadge(nudgeHud.Text, 0, nudgeHud.BadgeRect, IsGrid: true),
                    windowBounds,
                    _gridFont!,
                    _borderPen!,
                    BadgeFormat,
                    scaleX,
                    scaleY,
                    normalizedBadgeScale);
            }

            graphics.Flush(FlushIntention.Sync);
            if (!Upload(windowBounds))
            {
                DebugLog.Write("Overlay upload failed");
                return false;
            }

            if (DebugLog.Enabled)
            {
                var ms = (System.Diagnostics.Stopwatch.GetTimestamp() - started) * 1000.0 / System.Diagnostics.Stopwatch.Frequency;
                DebugLog.Write($"Overlay render {windowBounds.Width}x{windowBounds.Height} badges={badges.Count} surface={_surfaceWidth}x{_surfaceHeight} ms={ms:F1}");
            }

            return true;
        }
        catch (Exception ex)
        {
            DebugLog.Write("Overlay render failed: " + ex.GetType().Name);
            return false;
        }
    }

    public void Dispose()
    {
        DisposeSurface();
        DisposeFonts();
        DisposePalette();
        if (_hwnd != IntPtr.Zero)
        {
            NativeMethods.DestroyWindow(_hwnd);
            _hwnd = IntPtr.Zero;
        }

        IsValid = false;
    }

    private static StringFormat CreateBadgeFormat()
    {
        var format = new StringFormat(StringFormat.GenericTypographic)
        {
            Alignment = StringAlignment.Near,
            LineAlignment = StringAlignment.Center,
            FormatFlags = StringFormatFlags.NoWrap | StringFormatFlags.MeasureTrailingSpaces,
        };
        return format;
    }

    private bool EnsureSurface(int width, int height)
    {
        if (_graphics != null && _memoryDc != IntPtr.Zero && width <= _surfaceWidth && height <= _surfaceHeight)
        {
            return true;
        }

        DisposeSurface();
        var screenDc = NativeMethods.GetDC(IntPtr.Zero);
        if (screenDc == IntPtr.Zero)
        {
            return false;
        }

        try
        {
            var info = new NativeMethods.BITMAPINFO
            {
                bmiHeader = new NativeMethods.BITMAPINFOHEADER
                {
                    biSize = (uint)Marshal.SizeOf<NativeMethods.BITMAPINFOHEADER>(),
                    biWidth = width,
                    biHeight = -height,
                    biPlanes = 1,
                    biBitCount = 32,
                    biCompression = 0,
                    biSizeImage = (uint)(width * height * 4),
                },
            };
            _hBitmap = NativeMethods.CreateDIBSection(screenDc, ref info, DibRgbColors, out var bits, IntPtr.Zero, 0);
            if (_hBitmap == IntPtr.Zero || bits == IntPtr.Zero)
            {
                DisposeSurface();
                return false;
            }

            _memoryDc = NativeMethods.CreateCompatibleDC(screenDc);
            if (_memoryDc == IntPtr.Zero)
            {
                DisposeSurface();
                return false;
            }

            _oldBitmap = NativeMethods.SelectObject(_memoryDc, _hBitmap);
            _bitmap = new Bitmap(width, height, width * 4, PixelFormat.Format32bppPArgb, bits);
            _graphics = Graphics.FromImage(_bitmap);
            _surfaceWidth = width;
            _surfaceHeight = height;
            return true;
        }
        catch
        {
            DisposeSurface();
            return false;
        }
        finally
        {
            NativeMethods.ReleaseDC(IntPtr.Zero, screenDc);
        }
    }

    private void DisposeSurface()
    {
        _graphics?.Dispose();
        _graphics = null;
        _bitmap?.Dispose();
        _bitmap = null;
        if (_memoryDc != IntPtr.Zero)
        {
            if (_oldBitmap != IntPtr.Zero)
            {
                NativeMethods.SelectObject(_memoryDc, _oldBitmap);
                _oldBitmap = IntPtr.Zero;
            }

            if (_hBitmap != IntPtr.Zero)
            {
                NativeMethods.DeleteObject(_hBitmap);
                _hBitmap = IntPtr.Zero;
            }

            NativeMethods.DeleteDC(_memoryDc);
            _memoryDc = IntPtr.Zero;
        }
        else if (_hBitmap != IntPtr.Zero)
        {
            NativeMethods.DeleteObject(_hBitmap);
            _hBitmap = IntPtr.Zero;
        }

        _surfaceWidth = 0;
        _surfaceHeight = 0;
    }

    private void EnsurePalette(OverlayPalette palette)
    {
        if (_palette == palette && _badgeBackground != null)
        {
            return;
        }

        DisposePalette();
        _palette = palette;
        _badgeBackground = new SolidBrush(Color.FromArgb(palette.BadgeBack));
        _badgeText = new SolidBrush(Color.FromArgb(palette.BadgeText));
        _badgePrefix = new SolidBrush(Color.FromArgb(palette.BadgePrefix));
        _dimBrush = new SolidBrush(Color.FromArgb(palette.Dim));
    }

    private void DisposePalette()
    {
        _badgeBackground?.Dispose();
        _badgeBackground = null;
        _badgeText?.Dispose();
        _badgeText = null;
        _badgePrefix?.Dispose();
        _badgePrefix = null;
        _dimBrush?.Dispose();
        _dimBrush = null;
        _borderPen?.Dispose();
        _borderPen = null;
        _palette = null;
    }

    private void EnsureFonts(double scaleX, double scaleY, double badgeScale)
    {
        var sx = (float)scaleX;
        var sy = (float)(scaleY * badgeScale);
        var borderScale = (float)(scaleX * badgeScale);
        if (_hintFont != null && _gridFont != null && _borderPen != null
            && Math.Abs(_fontScaleX - sx) < 0.001f
            && Math.Abs(_fontScaleY - sy) < 0.001f
            && Math.Abs(_borderScale - borderScale) < 0.001f)
        {
            return;
        }

        DisposeFonts();
        _hintFont = new Font("Segoe UI", 12f * sy, FontStyle.Bold, GraphicsUnit.Pixel);
        _gridFont = new Font("Segoe UI", 13f * sy, FontStyle.Bold, GraphicsUnit.Pixel);
        _borderPen = new Pen(Color.FromArgb(_palette!.Value.Border), Math.Max(1f, borderScale));
        _fontScaleX = sx;
        _fontScaleY = sy;
        _borderScale = borderScale;
    }

    private void DisposeFonts()
    {
        _hintFont?.Dispose();
        _hintFont = null;
        _gridFont?.Dispose();
        _gridFont = null;
        foreach (var font in _fittedFonts.Values)
        {
            font.Dispose();
        }

        _fittedFonts.Clear();
        _borderPen?.Dispose();
        _borderPen = null;
        _fontScaleX = 0;
        _fontScaleY = 0;
        _borderScale = 0;
    }

    private Font FitFont(
        Graphics graphics,
        string label,
        Font baseFont,
        bool isGrid,
        float availableWidth,
        float availableHeight,
        StringFormat format)
    {
        var measured = graphics.MeasureString(label, baseFont, new PointF(0, 0), format);
        if (measured.Width <= availableWidth && measured.Height <= availableHeight)
        {
            return baseFont;
        }

        var size = (float)OverlayMetrics.FitFontSize(
            baseFont.Size,
            measured.Width,
            measured.Height,
            availableWidth,
            availableHeight);
        var font = GetFittedFont(isGrid, baseFont, size);
        for (var attempt = 0; attempt < 8; attempt++)
        {
            measured = graphics.MeasureString(label, font, new PointF(0, 0), format);
            if (measured.Width <= availableWidth && measured.Height <= availableHeight)
            {
                return font;
            }

            var nextKey = HalfPixelKey(font.Size) - 1;
            if (nextKey < 2)
            {
                return font;
            }

            font = GetFittedFontByKey(isGrid, baseFont, nextKey);
        }

        return font;
    }

    private static int HalfPixelKey(float size) => Math.Max(2, (int)Math.Floor(size * 2f));

    private Font GetFittedFont(bool isGrid, Font baseFont, float size)
    {
        if (size >= baseFont.Size)
        {
            return baseFont;
        }

        return GetFittedFontByKey(isGrid, baseFont, HalfPixelKey(size));
    }

    private Font GetFittedFontByKey(bool isGrid, Font baseFont, int halfPixels)
    {
        var key = (isGrid, halfPixels);
        if (!_fittedFonts.TryGetValue(key, out var font))
        {
            font = new Font(baseFont.FontFamily, halfPixels / 2f, baseFont.Style, GraphicsUnit.Pixel);
            _fittedFonts[key] = font;
        }

        return font;
    }

    private bool Upload(PixelRect windowBounds)
    {
        if (_memoryDc == IntPtr.Zero)
        {
            return false;
        }

        var screenDc = NativeMethods.GetDC(IntPtr.Zero);
        if (screenDc == IntPtr.Zero)
        {
            return false;
        }

        try
        {
            var size = new NativeMethods.SIZE { cx = windowBounds.Width, cy = windowBounds.Height };
            var source = new NativeMethods.POINT { X = 0, Y = 0 };
            var destination = new NativeMethods.POINT { X = windowBounds.X, Y = windowBounds.Y };
            var blend = new NativeMethods.BLENDFUNCTION
            {
                BlendOp = NativeMethods.AC_SRC_OVER,
                BlendFlags = 0,
                SourceConstantAlpha = 255,
                AlphaFormat = NativeMethods.AC_SRC_ALPHA,
            };

            if (!NativeMethods.UpdateLayeredWindow(
                _hwnd,
                screenDc,
                ref destination,
                ref size,
                _memoryDc,
                ref source,
                0,
                ref blend,
                NativeMethods.ULW_ALPHA))
            {
                return false;
            }
        }
        finally
        {
            NativeMethods.ReleaseDC(IntPtr.Zero, screenDc);
        }

        if (!_shown || _windowBounds != windowBounds)
        {
            NativeMethods.ShowWindow(_hwnd, NativeMethods.SW_SHOWNOACTIVATE);
            if (!NativeMethods.SetWindowPos(
                _hwnd,
                NativeMethods.HWND_TOPMOST,
                windowBounds.X,
                windowBounds.Y,
                windowBounds.Width,
                windowBounds.Height,
                NativeMethods.SWP_NOACTIVATE | NativeMethods.SWP_SHOWWINDOW))
            {
                return false;
            }

            _shown = true;
            _windowBounds = windowBounds;
        }

        return true;
    }

    private static PixelRect GetCellBounds(IReadOnlyList<GridCell> cells)
    {
        var left = int.MaxValue;
        var top = int.MaxValue;
        var right = int.MinValue;
        var bottom = int.MinValue;
        foreach (var cell in cells)
        {
            left = Math.Min(left, cell.Bounds.X);
            top = Math.Min(top, cell.Bounds.Y);
            right = Math.Max(right, cell.Bounds.Right);
            bottom = Math.Max(bottom, cell.Bounds.Bottom);
        }

        return new PixelRect(left, top, right - left, bottom - top);
    }

    private void DrawGridLines(
        Graphics graphics,
        IReadOnlyList<GridCell> cells,
        PixelRect extent,
        PixelRect windowBounds,
        double scaleX,
        double badgeScale)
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

        var left = extent.X - windowBounds.X;
        var top = extent.Y - windowBounds.Y;
        var right = extent.Right - windowBounds.X;
        var bottom = extent.Bottom - windowBounds.Y;
        var state = graphics.Save();
        graphics.SetClip(new RectangleF(left, top, extent.Width, extent.Height));
        using var pen = new Pen(
            Color.FromArgb(_palette!.Value.GridLine),
            Math.Max(1f, (float)(scaleX * badgeScale)));
        foreach (var x in xs)
        {
            var localX = x - windowBounds.X;
            graphics.DrawLine(pen, localX, top, localX, bottom);
        }

        foreach (var y in ys)
        {
            var localY = y - windowBounds.Y;
            graphics.DrawLine(pen, left, localY, right, localY);
        }

        graphics.Restore(state);
    }

    private void DrawCrosshair(
        Graphics graphics,
        NudgeHud hud,
        PixelRect cellBounds,
        PixelRect windowBounds,
        double scaleX,
        double badgeScale)
    {
        if (cellBounds.Width <= 0 || cellBounds.Height <= 0)
        {
            return;
        }

        var left = cellBounds.X - windowBounds.X;
        var top = cellBounds.Y - windowBounds.Y;
        var pointerX = hud.PointerX - windowBounds.X;
        var pointerY = hud.PointerY - windowBounds.Y;
        var state = graphics.Save();
        graphics.SetClip(new RectangleF(left, top, cellBounds.Width, cellBounds.Height));
        // Border keeps the default gold crosshair and maps to window text under high contrast.
        using var pen = new Pen(
            Color.FromArgb(_palette!.Value.Border),
            Math.Max(1f, (float)(scaleX * badgeScale)));
        graphics.DrawLine(pen, pointerX, top, pointerX, top + cellBounds.Height);
        graphics.DrawLine(pen, left, pointerY, left + cellBounds.Width, pointerY);
        graphics.Restore(state);
    }

    private void DrawBadge(
        Graphics graphics,
        OverlayBadge badge,
        PixelRect windowBounds,
        Font font,
        Pen borderPen,
        StringFormat format,
        double scaleX,
        double scaleY,
        double badgeScale)
    {
        var rect = new RectangleF(
            badge.PhysicalRect.X - windowBounds.X,
            badge.PhysicalRect.Y - windowBounds.Y,
            badge.PhysicalRect.Width,
            badge.PhysicalRect.Height);
        var radius = Math.Max(2f, (float)(3.0 * Math.Min(scaleX, scaleY) * badgeScale));

        using var path = new GraphicsPath();
        var diameter = radius * 2f;
        path.AddArc(rect.X, rect.Y, diameter, diameter, 180, 90);
        path.AddArc(rect.Right - diameter, rect.Y, diameter, diameter, 270, 90);
        path.AddArc(rect.Right - diameter, rect.Bottom - diameter, diameter, diameter, 0, 90);
        path.AddArc(rect.X, rect.Bottom - diameter, diameter, diameter, 90, 90);
        path.CloseFigure();

        graphics.FillPath(_badgeBackground!, path);
        graphics.DrawPath(borderPen, path);

        var label = badge.Label;
        var fittedFont = FitFont(
            graphics,
            label,
            font,
            badge.IsGrid,
            Math.Max(1f, rect.Width - 4f),
            Math.Max(1f, rect.Height - 2f),
            format);
        var prefixLength = Math.Clamp(badge.PrefixLength, 0, label.Length);
        var labelWidth = graphics.MeasureString(label, fittedFont, new PointF(0, 0), format).Width;
        var x = rect.X + (rect.Width - labelWidth) / 2f;

        if (prefixLength == 0)
        {
            graphics.DrawString(label, fittedFont, _badgeText!, new RectangleF(x, rect.Y, labelWidth + 2f, rect.Height), format);
            return;
        }

        var prefix = label[..prefixLength];
        var rest = label[prefixLength..];
        var prefixWidth = graphics.MeasureString(prefix, fittedFont, new PointF(0, 0), format).Width;
        graphics.DrawString(prefix, fittedFont, _badgePrefix!, new RectangleF(x, rect.Y, prefixWidth + 2f, rect.Height), format);
        if (rest.Length > 0)
        {
            graphics.DrawString(rest, fittedFont, _badgeText!, new RectangleF(x + prefixWidth, rect.Y, labelWidth - prefixWidth + 2f, rect.Height), format);
        }
    }

    private static void EnsureClassRegistered()
    {
        if (_classRegistered)
        {
            return;
        }

        var wc = new NativeMethods.WNDCLASSEXW
        {
            cbSize = Marshal.SizeOf<NativeMethods.WNDCLASSEXW>(),
            style = 0,
            lpfnWndProc = Marshal.GetFunctionPointerForDelegate(WindowProc),
            hInstance = NativeMethods.GetModuleHandleW(null),
            hCursor = NativeMethods.LoadCursorW(IntPtr.Zero, NativeMethods.IDC_ARROW),
            hbrBackground = IntPtr.Zero,
            lpszClassName = ClassName,
        };
        NativeMethods.RegisterClassExW(ref wc);
        _classRegistered = true;
    }

    private static IntPtr OverlayWndProc(IntPtr hWnd, uint msg, IntPtr wParam, IntPtr lParam)
    {
        switch (msg)
        {
            case NativeMethods.WM_MOUSEACTIVATE:
                return new IntPtr(MaNoActivate);
            case NativeMethods.WM_NCHITTEST:
                return new IntPtr(HtTransparent);
            case NativeMethods.WM_ERASEBKGND:
                return new IntPtr(1);
            default:
                return NativeMethods.DefWindowProcW(hWnd, msg, wParam, lParam);
        }
    }
}
