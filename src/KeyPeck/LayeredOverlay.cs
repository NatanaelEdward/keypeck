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

    private static readonly NativeMethods.WndProc WindowProc = OverlayWndProc;
    private static readonly Brush BadgeBackground = new SolidBrush(Color.FromArgb(255, 247, 133));
    private static readonly Brush BadgeText = new SolidBrush(Color.FromArgb(17, 17, 17));
    private static readonly Brush BadgePrefix = new SolidBrush(Color.FromArgb(122, 96, 0));
    private static readonly Color BadgeBorderColor = Color.FromArgb(227, 190, 35);
    private static bool _classRegistered;

    private IntPtr _hwnd;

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
    }

    public void Render(
        PixelRect windowBounds,
        IReadOnlyList<OverlayBadge> badges,
        IReadOnlyList<GridCell>? cells,
        bool dim,
        double scaleX,
        double scaleY)
    {
        if (_hwnd == IntPtr.Zero || windowBounds.Width <= 0 || windowBounds.Height <= 0)
        {
            return;
        }

        var width = windowBounds.Width;
        var height = windowBounds.Height;
        using var bitmap = new Bitmap(width, height, PixelFormat.Format32bppPArgb);
        using (var graphics = Graphics.FromImage(bitmap))
        {
            graphics.SmoothingMode = SmoothingMode.AntiAlias;
            graphics.TextRenderingHint = TextRenderingHint.AntiAliasGridFit;
            graphics.Clear(Color.Transparent);

            if (dim)
            {
                using var dimBrush = new SolidBrush(Color.FromArgb(0x24, 0, 0, 0));
                graphics.FillRectangle(dimBrush, 0, 0, width, height);
            }

            if (cells is { Count: > 0 })
            {
                DrawGridLines(graphics, cells, windowBounds, scaleX);
            }

            if (badges.Count > 0)
            {
                var hintFont = new Font("Segoe UI", 12f * (float)scaleY, FontStyle.Bold, GraphicsUnit.Pixel);
                var gridFont = new Font("Segoe UI", 13f * (float)scaleY, FontStyle.Bold, GraphicsUnit.Pixel);
                using var borderPen = new Pen(BadgeBorderColor, Math.Max(1f, (float)scaleX));
                using var generic = StringFormat.GenericTypographic;
                using var format = new StringFormat(generic)
                {
                    Alignment = StringAlignment.Near,
                    LineAlignment = StringAlignment.Center,
                    FormatFlags = StringFormatFlags.NoWrap | StringFormatFlags.MeasureTrailingSpaces,
                };

                try
                {
                    foreach (var badge in badges)
                    {
                        DrawBadge(graphics, badge, windowBounds, badge.IsGrid ? gridFont : hintFont, borderPen, format, scaleX, scaleY);
                    }
                }
                finally
                {
                    hintFont.Dispose();
                    gridFont.Dispose();
                }
            }
        }

        Upload(bitmap, windowBounds);
    }

    public void Dispose()
    {
        if (_hwnd != IntPtr.Zero)
        {
            NativeMethods.DestroyWindow(_hwnd);
            _hwnd = IntPtr.Zero;
        }
    }

    private void Upload(Bitmap bitmap, PixelRect windowBounds)
    {
        var screenDc = NativeMethods.GetDC(IntPtr.Zero);
        var memoryDc = IntPtr.Zero;
        var hBitmap = IntPtr.Zero;
        var oldBitmap = IntPtr.Zero;
        try
        {
            if (screenDc == IntPtr.Zero)
            {
                return;
            }

            memoryDc = NativeMethods.CreateCompatibleDC(screenDc);
            if (memoryDc == IntPtr.Zero)
            {
                return;
            }

            hBitmap = bitmap.GetHbitmap(Color.FromArgb(0));
            if (hBitmap == IntPtr.Zero)
            {
                return;
            }

            oldBitmap = NativeMethods.SelectObject(memoryDc, hBitmap);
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

            NativeMethods.UpdateLayeredWindow(
                _hwnd,
                screenDc,
                ref destination,
                ref size,
                memoryDc,
                ref source,
                0,
                ref blend,
                NativeMethods.ULW_ALPHA);
        }
        finally
        {
            if (oldBitmap != IntPtr.Zero)
            {
                NativeMethods.SelectObject(memoryDc, oldBitmap);
            }

            if (hBitmap != IntPtr.Zero)
            {
                NativeMethods.DeleteObject(hBitmap);
            }

            if (memoryDc != IntPtr.Zero)
            {
                NativeMethods.DeleteDC(memoryDc);
            }

            if (screenDc != IntPtr.Zero)
            {
                NativeMethods.ReleaseDC(IntPtr.Zero, screenDc);
            }
        }

        NativeMethods.ShowWindow(_hwnd, NativeMethods.SW_SHOWNOACTIVATE);
        NativeMethods.SetWindowPos(
            _hwnd,
            NativeMethods.HWND_TOPMOST,
            windowBounds.X,
            windowBounds.Y,
            windowBounds.Width,
            windowBounds.Height,
            NativeMethods.SWP_NOACTIVATE | NativeMethods.SWP_SHOWWINDOW);
    }

    private static void DrawGridLines(Graphics graphics, IReadOnlyList<GridCell> cells, PixelRect windowBounds, double scaleX)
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

        using var pen = new Pen(Color.FromArgb(0x80, 255, 255, 255), Math.Max(1f, (float)scaleX));
        foreach (var x in xs)
        {
            var localX = x - windowBounds.X;
            graphics.DrawLine(pen, localX, 0, localX, windowBounds.Height);
        }

        foreach (var y in ys)
        {
            var localY = y - windowBounds.Y;
            graphics.DrawLine(pen, 0, localY, windowBounds.Width, localY);
        }
    }

    private static void DrawBadge(
        Graphics graphics,
        OverlayBadge badge,
        PixelRect windowBounds,
        Font font,
        Pen borderPen,
        StringFormat format,
        double scaleX,
        double scaleY)
    {
        var rect = new RectangleF(
            badge.PhysicalRect.X - windowBounds.X,
            badge.PhysicalRect.Y - windowBounds.Y,
            badge.PhysicalRect.Width,
            badge.PhysicalRect.Height);
        var radius = Math.Max(2f, (float)(3.0 * Math.Min(scaleX, scaleY)));

        using var path = new GraphicsPath();
        var diameter = radius * 2f;
        path.AddArc(rect.X, rect.Y, diameter, diameter, 180, 90);
        path.AddArc(rect.Right - diameter, rect.Y, diameter, diameter, 270, 90);
        path.AddArc(rect.Right - diameter, rect.Bottom - diameter, diameter, diameter, 0, 90);
        path.AddArc(rect.X, rect.Bottom - diameter, diameter, diameter, 90, 90);
        path.CloseFigure();

        graphics.FillPath(BadgeBackground, path);
        graphics.DrawPath(borderPen, path);

        var label = badge.Label;
        var prefixLength = Math.Clamp(badge.PrefixLength, 0, label.Length);
        var labelWidth = graphics.MeasureString(label, font, new PointF(0, 0), format).Width;
        var x = rect.X + (rect.Width - labelWidth) / 2f;

        if (prefixLength == 0)
        {
            graphics.DrawString(label, font, BadgeText, new RectangleF(x, rect.Y, labelWidth + 2f, rect.Height), format);
            return;
        }

        var prefix = label[..prefixLength];
        var rest = label[prefixLength..];
        var prefixWidth = graphics.MeasureString(prefix, font, new PointF(0, 0), format).Width;
        graphics.DrawString(prefix, font, BadgePrefix, new RectangleF(x, rect.Y, prefixWidth + 2f, rect.Height), format);
        if (rest.Length > 0)
        {
            graphics.DrawString(rest, font, BadgeText, new RectangleF(x + prefixWidth, rect.Y, labelWidth - prefixWidth + 2f, rect.Height), format);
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
