using VimiumDesktop.Core;
using VimiumDesktop.Native;

namespace VimiumDesktop;

internal static class DesktopIconScanner
{
    private const uint LvmGetItemCount = 0x1004;
    private const uint LvmGetItemRect = 0x100E;
    private const uint SmtoAbortIfHung = 0x0002;
    private const uint ProcessAccess = 0x0008 | 0x0010 | 0x0020 | 0x0400;
    private const uint MemCommit = 0x1000;
    private const uint MemReserve = 0x2000;
    private const uint PageReadWrite = 0x04;
    private const uint MemRelease = 0x8000;
    private const int RemoteBufferSize = 64;

    public static List<HintTarget> Scan(
        IntPtr foregroundHwnd,
        AppSettings settings,
        PixelRect virtualScreen,
        int maxTargets,
        CancellationToken ct)
    {
        var targets = new List<HintTarget>();
        if (maxTargets <= 0 || settings.ShouldSkipProcess("explorer"))
        {
            return targets;
        }

        var (rootWindow, listView) = FindDesktopListView();
        if (listView == IntPtr.Zero || !NativeMethods.IsWindowVisible(listView))
        {
            return targets;
        }

        NativeMethods.GetWindowThreadProcessId(listView, out var pid);
        if (pid == 0 || pid == Environment.ProcessId)
        {
            return targets;
        }

        var process = NativeMethods.OpenProcess(ProcessAccess, false, pid);
        if (process == IntPtr.Zero)
        {
            return targets;
        }

        var remote = NativeMethods.VirtualAllocEx(
            process,
            IntPtr.Zero,
            new IntPtr(RemoteBufferSize),
            MemCommit | MemReserve,
            PageReadWrite);
        if (remote == IntPtr.Zero)
        {
            NativeMethods.CloseHandle(process);
            return targets;
        }

        try
        {
            if (!SendLv(listView, LvmGetItemCount, IntPtr.Zero, IntPtr.Zero, out var countResult))
            {
                return targets;
            }

            var count = countResult.ToInt32();
            if (count <= 0)
            {
                return targets;
            }

            var isForeground = foregroundHwnd == rootWindow || foregroundHwnd == listView;
            var limit = Math.Min(count, maxTargets);
            var rectBytes = new byte[16];
            for (var i = 0; i < limit; i++)
            {
                if ((i & 15) == 0)
                {
                    ct.ThrowIfCancellationRequested();
                }

                if (!TryGetItemBounds(process, remote, listView, i, rectBytes, out var bounds) || !bounds.Intersects(virtualScreen))
                {
                    continue;
                }

                var clickPoint = UiaScanner.FindVisibleClickPoint(rootWindow, bounds, virtualScreen);
                if (clickPoint == null)
                {
                    continue;
                }

                var monitorHandle = NativeMethods.MonitorFromPoint(
                    new NativeMethods.POINT { X = clickPoint.Value.X, Y = clickPoint.Value.Y },
                    NativeMethods.MONITOR_DEFAULTTONEAREST);

                targets.Add(new HintTarget(
                    rootWindow,
                    bounds,
                    clickPoint.Value.X,
                    clickPoint.Value.Y,
                    monitorHandle,
                    isForeground,
                    "DesktopIcon"));
            }
        }
        finally
        {
            NativeMethods.VirtualFreeEx(process, remote, IntPtr.Zero, MemRelease);
            NativeMethods.CloseHandle(process);
        }

        return targets;
    }

    private static (IntPtr RootWindow, IntPtr ListView) FindDesktopListView()
    {
        var foundRoot = IntPtr.Zero;
        var foundList = IntPtr.Zero;

        NativeMethods.EnumWindowsProc topProc = (hwnd, _) =>
        {
            var className = NativeMethods.GetClassName(hwnd);
            if (className is not ("Progman" or "WorkerW"))
            {
                return true;
            }

            var defView = IntPtr.Zero;
            NativeMethods.EnumWindowsProc childProc = (child, _) =>
            {
                if (NativeMethods.GetClassName(child) == "SHELLDLL_DefView")
                {
                    defView = child;
                    return false;
                }

                return true;
            };
            NativeMethods.EnumChildWindows(hwnd, childProc, IntPtr.Zero);
            GC.KeepAlive(childProc);
            if (defView == IntPtr.Zero)
            {
                return true;
            }

            var listView = IntPtr.Zero;
            NativeMethods.EnumWindowsProc listProc = (child, _) =>
            {
                if (NativeMethods.GetClassName(child) == "SysListView32")
                {
                    listView = child;
                    return false;
                }

                return true;
            };
            NativeMethods.EnumChildWindows(defView, listProc, IntPtr.Zero);
            GC.KeepAlive(listProc);

            if (listView == IntPtr.Zero)
            {
                return true;
            }

            foundRoot = hwnd;
            foundList = listView;
            return false;
        };

        NativeMethods.EnumWindows(topProc, IntPtr.Zero);
        GC.KeepAlive(topProc);
        return (foundRoot, foundList);
    }

    private static bool TryGetItemBounds(
        IntPtr process,
        IntPtr remote,
        IntPtr listView,
        int index,
        byte[] rectBytes,
        out PixelRect bounds)
    {
        bounds = default;
        Array.Clear(rectBytes);
        if (!WriteBytes(process, remote, rectBytes, rectBytes.Length))
        {
            return false;
        }

        if (!SendLv(listView, LvmGetItemRect, new IntPtr(index), remote, out var result) || result == IntPtr.Zero)
        {
            return false;
        }

        if (!ReadBytes(process, remote, rectBytes, rectBytes.Length))
        {
            return false;
        }

        var left = BitConverter.ToInt32(rectBytes, 0);
        var top = BitConverter.ToInt32(rectBytes, 4);
        var right = BitConverter.ToInt32(rectBytes, 8);
        var bottom = BitConverter.ToInt32(rectBytes, 12);
        if (right - left < 8 || bottom - top < 8)
        {
            return false;
        }

        var topLeft = new NativeMethods.POINT { X = left, Y = top };
        var bottomRight = new NativeMethods.POINT { X = right, Y = bottom };
        if (!NativeMethods.ClientToScreen(listView, ref topLeft) || !NativeMethods.ClientToScreen(listView, ref bottomRight))
        {
            return false;
        }

        bounds = new PixelRect(
            topLeft.X,
            topLeft.Y,
            bottomRight.X - topLeft.X,
            bottomRight.Y - topLeft.Y);
        return bounds.Width >= 8 && bounds.Height >= 8;
    }

    private static bool SendLv(IntPtr listView, uint message, IntPtr wParam, IntPtr lParam, out IntPtr result)
    {
        var sent = NativeMethods.SendMessageTimeoutW(
            listView,
            message,
            wParam,
            lParam,
            SmtoAbortIfHung,
            150,
            out result);
        return sent != IntPtr.Zero;
    }

    private static bool WriteBytes(IntPtr process, IntPtr address, byte[] data, int count) =>
        NativeMethods.WriteProcessMemory(process, address, data, new IntPtr(count), out _);

    private static bool ReadBytes(IntPtr process, IntPtr address, byte[] buffer, int count) =>
        NativeMethods.ReadProcessMemory(process, address, buffer, new IntPtr(count), out _);
}
