using VimiumDesktop.Core;
using VimiumDesktop.Native;

namespace VimiumDesktop;

internal sealed class OverlayManager : IDisposable
{
    private readonly List<MonitorInfo> _monitors;
    private readonly Dictionary<IntPtr, LayeredOverlay> _overlays = new();

    public OverlayManager()
    {
        _monitors = Monitors.Enumerate().ToList();
    }

    public MonitorInfo GetMonitorForWindow(IntPtr hwnd)
    {
        var handle = NativeMethods.MonitorFromWindow(hwnd, NativeMethods.MONITOR_DEFAULTTONEAREST);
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
        var visibleBadges = new Dictionary<IntPtr, List<OverlayBadge>>();
        var unionBounds = new Dictionary<IntPtr, PixelRect>();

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
                visibleBadges[monitor.Handle] = new List<OverlayBadge>();
            }

            var (width, height) = HintBadgeSize(label, monitor);
            var badgeRect = BadgePlacer.Place(target.Bounds, width, height, monitor.Bounds, occupied[monitor.Handle]);
            occupied[monitor.Handle].Add(badgeRect);

            var badge = new OverlayBadge(label, prefix.Length, badgeRect, IsGrid: false);
            if (visibleIndices == null || visibleIndices.Contains(i))
            {
                visibleBadges[monitor.Handle].Add(badge);
            }

            if (unionBounds.TryGetValue(monitor.Handle, out var union))
            {
                var left = Math.Min(union.X, badgeRect.X);
                var top = Math.Min(union.Y, badgeRect.Y);
                var right = Math.Max(union.Right, badgeRect.Right);
                var bottom = Math.Max(union.Bottom, badgeRect.Bottom);
                unionBounds[monitor.Handle] = new PixelRect(left, top, right - left, bottom - top);
            }
            else
            {
                unionBounds[monitor.Handle] = badgeRect;
            }
        }

        var shown = new HashSet<IntPtr>();
        foreach (var (handle, badges) in visibleBadges)
        {
            if (badges.Count == 0 || !unionBounds.TryGetValue(handle, out var bounds))
            {
                continue;
            }

            var monitor = monitorsByHandle[handle];
            var overlay = GetOrCreateOverlay(handle);
            overlay.Render(bounds, badges, cells: null, dim: false, monitor.DpiScaleX, monitor.DpiScaleY);
            shown.Add(handle);
        }

        RemoveUnshown(shown);
    }

    public void ShowGrid(
        MonitorInfo monitor,
        IReadOnlyList<GridCell> cells,
        string prefix,
        IReadOnlySet<int>? visibleIndices = null)
    {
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

        var overlay = GetOrCreateOverlay(monitor.Handle);
        overlay.Render(monitor.Bounds, badges, cells, dim: true, monitor.DpiScaleX, monitor.DpiScaleY);
        RemoveUnshown(new HashSet<IntPtr> { monitor.Handle });
    }

    public void HideAll()
    {
        foreach (var overlay in _overlays.Values)
        {
            overlay.Dispose();
        }

        _overlays.Clear();
    }

    public void Dispose()
    {
        HideAll();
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

    private LayeredOverlay GetOrCreateOverlay(IntPtr monitorHandle)
    {
        if (!_overlays.TryGetValue(monitorHandle, out var overlay))
        {
            overlay = new LayeredOverlay();
            _overlays[monitorHandle] = overlay;
        }

        return overlay;
    }

    private void RemoveUnshown(HashSet<IntPtr> shown)
    {
        if (_overlays.Count == 0)
        {
            return;
        }

        var toRemove = new List<IntPtr>();
        foreach (var handle in _overlays.Keys)
        {
            if (!shown.Contains(handle))
            {
                toRemove.Add(handle);
            }
        }

        foreach (var handle in toRemove)
        {
            _overlays[handle].Dispose();
            _overlays.Remove(handle);
        }
    }

    private static (int Width, int Height) HintBadgeSize(string label, MonitorInfo monitor) => (
        (int)Math.Ceiling((9 * label.Length + 12) * monitor.DpiScaleX),
        (int)Math.Ceiling(19 * monitor.DpiScaleY));

    private static (int Width, int Height) GridBadgeSize(string label, MonitorInfo monitor) => (
        (int)Math.Ceiling((10 * label.Length + 16) * monitor.DpiScaleX),
        (int)Math.Ceiling(24 * monitor.DpiScaleY));
}
