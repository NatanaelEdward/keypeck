using VimiumDesktop.Core;
using VimiumDesktop.Native;

namespace VimiumDesktop;

internal sealed class OverlayManager : IDisposable
{
    private readonly List<MonitorInfo> _monitors;
    private readonly Dictionary<IntPtr, OverlayWindow> _windows = new();
    private bool _visible;

    public OverlayManager()
    {
        _monitors = Monitors.Enumerate().ToList();
    }

    public bool IsVisible => _visible;

    public MonitorInfo GetMonitorForWindow(IntPtr hwnd)
    {
        var handle = NativeMethods.MonitorFromWindow(hwnd, NativeMethods.MONITOR_DEFAULTTONEAREST);
        return ResolveMonitor(handle);
    }

    public MonitorInfo GetMonitorForPoint(int x, int y)
    {
        var handle = NativeMethods.MonitorFromPoint(new NativeMethods.POINT { X = x, Y = y }, NativeMethods.MONITOR_DEFAULTTONEAREST);
        return ResolveMonitor(handle);
    }

    public void ShowHints(
        IReadOnlyList<HintTarget> targets,
        IReadOnlyList<string> labels,
        string prefix,
        IReadOnlySet<int>? visibleIndices = null)
    {
        var monitorsByHandle = new Dictionary<IntPtr, MonitorInfo>();
        var occupied = new Dictionary<IntPtr, List<PixelRect>>();
        var badgesByMonitor = new Dictionary<IntPtr, List<OverlayBadge>>();

        for (var i = 0; i < targets.Count && i < labels.Count; i++)
        {
            var target = targets[i];
            var label = labels[i];
            if (label.Length == 0)
            {
                continue;
            }

            var monitor = ResolveMonitor(target.MonitorHandle);
            if (!monitorsByHandle.ContainsKey(monitor.Handle))
            {
                monitorsByHandle[monitor.Handle] = monitor;
                occupied[monitor.Handle] = new List<PixelRect>();
                badgesByMonitor[monitor.Handle] = new List<OverlayBadge>();
            }

            var (width, height) = HintBadgeSize(label, monitor);
            var badgeRect = BadgePlacer.Place(target.Bounds, width, height, monitor.Bounds, occupied[monitor.Handle]);
            occupied[monitor.Handle].Add(badgeRect);

            if (visibleIndices == null || visibleIndices.Contains(i))
            {
                badgesByMonitor[monitor.Handle].Add(new OverlayBadge(label, prefix.Length, badgeRect, IsGrid: false));
            }
        }

        var shown = new HashSet<IntPtr>();
        foreach (var (handle, badges) in badgesByMonitor)
        {
            if (badges.Count == 0)
            {
                HideWindow(handle);
                continue;
            }

            var window = GetOrCreateWindow(monitorsByHandle[handle]);
            window.Render(badges, cells: null, dim: false);
            shown.Add(handle);
        }

        foreach (var (handle, window) in _windows)
        {
            if (!shown.Contains(handle))
            {
                window.HideOverlay();
            }
        }

        _visible = shown.Count > 0;
    }

    public void ShowGrid(
        MonitorInfo monitor,
        IReadOnlyList<GridCell> cells,
        string prefix,
        IReadOnlySet<int>? visibleIndices = null)
    {
        foreach (var (handle, window) in _windows)
        {
            if (handle != monitor.Handle)
            {
                window.HideOverlay();
            }
        }

        var badges = new List<OverlayBadge>();
        for (var i = 0; i < cells.Count; i++)
        {
            if (visibleIndices != null && !visibleIndices.Contains(i))
            {
                continue;
            }

            var cell = cells[i];
            var (width, height) = GridBadgeSize(cell.Label, monitor);
            var rect = new PixelRect(
                cell.Bounds.X + Math.Max(0, (cell.Bounds.Width - width) / 2),
                cell.Bounds.Y + Math.Max(0, (cell.Bounds.Height - height) / 2),
                width,
                height);
            badges.Add(new OverlayBadge(cell.Label, prefix.Length, rect, IsGrid: true));
        }

        var overlay = GetOrCreateWindow(monitor);
        overlay.Render(badges, cells, dim: true);
        _visible = true;
    }

    public void HideAll()
    {
        foreach (var window in _windows.Values)
        {
            window.HideOverlay();
        }

        _visible = false;
    }

    public void Dispose()
    {
        HideAll();
        foreach (var window in _windows.Values)
        {
            window.Close();
        }

        _windows.Clear();
    }

    private MonitorInfo ResolveMonitor(IntPtr handle)
    {
        foreach (var monitor in _monitors)
        {
            if (monitor.Handle == handle)
            {
                return monitor;
            }
        }

        var resolved = Monitors.FromHandle(handle);
        _monitors.Add(resolved);
        return resolved;
    }

    private OverlayWindow GetOrCreateWindow(MonitorInfo monitor)
    {
        if (!_windows.TryGetValue(monitor.Handle, out var window))
        {
            window = new OverlayWindow(monitor);
            _windows[monitor.Handle] = window;
        }

        return window;
    }

    private void HideWindow(IntPtr handle)
    {
        if (_windows.TryGetValue(handle, out var window))
        {
            window.HideOverlay();
        }
    }

    private static (int Width, int Height) HintBadgeSize(string label, MonitorInfo monitor) => (
        (int)Math.Ceiling((9 * label.Length + 12) * monitor.DpiScaleX),
        (int)Math.Ceiling(19 * monitor.DpiScaleY));

    private static (int Width, int Height) GridBadgeSize(string label, MonitorInfo monitor) => (
        (int)Math.Ceiling((10 * label.Length + 16) * monitor.DpiScaleX),
        (int)Math.Ceiling(24 * monitor.DpiScaleY));
}
