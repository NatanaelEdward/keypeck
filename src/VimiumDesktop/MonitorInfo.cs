using System.Runtime.InteropServices;
using VimiumDesktop.Core;
using VimiumDesktop.Native;

namespace VimiumDesktop;

internal sealed record MonitorInfo(IntPtr Handle, PixelRect Bounds, bool IsPrimary, double DpiScaleX = 1.0, double DpiScaleY = 1.0);

internal static class Monitors
{
    private const uint MonitorInfoPrimary = 1;

    public static IReadOnlyList<MonitorInfo> Enumerate()
    {
        var monitors = new List<MonitorInfo>();
        NativeMethods.MonitorEnumProc callback = (IntPtr handle, IntPtr hdc, ref NativeMethods.RECT rect, IntPtr data) =>
        {
            var info = new NativeMethods.MONITORINFO
            {
                cbSize = Marshal.SizeOf<NativeMethods.MONITORINFO>(),
            };
            if (NativeMethods.GetMonitorInfoW(handle, ref info))
            {
                monitors.Add(Create(handle, info));
            }

            return true;
        };

        NativeMethods.EnumDisplayMonitors(IntPtr.Zero, IntPtr.Zero, callback, IntPtr.Zero);
        GC.KeepAlive(callback);
        if (monitors.Count == 0)
        {
            var bounds = GetVirtualScreen();
            monitors.Add(new MonitorInfo(IntPtr.Zero, bounds, true));
        }

        return monitors;
    }

    public static MonitorInfo FromHandle(IntPtr handle)
    {
        if (handle != IntPtr.Zero)
        {
            var info = new NativeMethods.MONITORINFO
            {
                cbSize = Marshal.SizeOf<NativeMethods.MONITORINFO>(),
            };
            if (NativeMethods.GetMonitorInfoW(handle, ref info))
            {
                return Create(handle, info);
            }
        }

        return Enumerate()[0];
    }

    public static MonitorInfo FromWindow(IntPtr hwnd) =>
        FromHandle(NativeMethods.MonitorFromWindow(hwnd, NativeMethods.MONITOR_DEFAULTTONEAREST));

    public static MonitorInfo FromPoint(int x, int y) =>
        FromHandle(NativeMethods.MonitorFromPoint(new NativeMethods.POINT { X = x, Y = y }, NativeMethods.MONITOR_DEFAULTTONEAREST));

    public static PixelRect GetVirtualScreen() => new(
        NativeMethods.GetSystemMetrics(NativeMethods.SM_XVIRTUALSCREEN),
        NativeMethods.GetSystemMetrics(NativeMethods.SM_YVIRTUALSCREEN),
        NativeMethods.GetSystemMetrics(NativeMethods.SM_CXVIRTUALSCREEN),
        NativeMethods.GetSystemMetrics(NativeMethods.SM_CYVIRTUALSCREEN));

    private static MonitorInfo Create(IntPtr handle, NativeMethods.MONITORINFO info)
    {
        var scaleX = 1.0;
        var scaleY = 1.0;
        try
        {
            if (NativeMethods.GetDpiForMonitor(handle, 0, out var dpiX, out var dpiY) == 0 && dpiX > 0 && dpiY > 0)
            {
                scaleX = dpiX / 96.0;
                scaleY = dpiY / 96.0;
            }
        }
        catch
        {
        }

        var rect = info.rcMonitor;
        var bounds = new PixelRect(rect.Left, rect.Top, rect.Right - rect.Left, rect.Bottom - rect.Top);
        return new MonitorInfo(handle, bounds, (info.dwFlags & MonitorInfoPrimary) != 0, scaleX, scaleY);
    }
}
