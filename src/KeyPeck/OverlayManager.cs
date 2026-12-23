using KeyPeck.Core;
using KeyPeck.Native;

namespace KeyPeck;

internal sealed class OverlayManager : IDisposable
{
    private readonly List<MonitorInfo> _monitors;
    private readonly Dictionary<IntPtr, LayeredOverlay> _overlays = new();
    private IReadOnlyList<HintTarget>? _cachedTargets;
    private IReadOnlyList<string>? _cachedLabels;
    private Dictionary<IntPtr, MonitorInfo>? _cachedMonitors;
    private Dictionary<IntPtr, List<HintBadgeLayout>>? _cachedBadges;
    private double _cachedBadgeScale = 1.0;

    public OverlayManager()
    {
        _monitors = Monitors.Enumerate().ToList();
    }

    public MonitorInfo GetMonitorForWindow(IntPtr hwnd)
    {
        _monitors.Clear();
        _monitors.AddRange(Monitors.Enumerate());
        var handle = NativeMethods.MonitorFromWindow(hwnd, NativeMethods.MONITOR_DEFAULTTONEAREST);
        return ResolveMonitor(handle);
    }

    public IReadOnlyList<MonitorInfo> GetOrderedMonitors() =>
        Monitors.Enumerate()
            .OrderBy(monitor => monitor.Bounds.X)
            .ThenBy(monitor => monitor.Bounds.Y)
            .ThenBy(monitor => monitor.Handle.ToInt64())
            .ToList();

    public MonitorInfo? NextMonitor(IntPtr currentHandle)
    {
        var ordered = GetOrderedMonitors();
        if (ordered.Count == 0)
        {
            return null;
        }

        for (var i = 0; i < ordered.Count; i++)
        {
            if (ordered[i].Handle == currentHandle)
            {
                return ordered[(i + 1) % ordered.Count];
            }
        }

        return ordered[0];
    }

    public bool ShowHints(
        IReadOnlyList<HintTarget> targets,
        IReadOnlyList<string> labels,
        string prefix,
        IReadOnlySet<int>? visibleIndices = null,
        double badgeScale = 1.0)
    {
        EnsureHintLayout(targets, labels, badgeScale);
        if (_cachedMonitors == null || _cachedBadges == null)
        {
            return false;
        }

        var visibleBadges = new Dictionary<IntPtr, List<OverlayBadge>>();
        var unionBounds = new Dictionary<IntPtr, PixelRect>();
        foreach (var (handle, entries) in _cachedBadges)
        {
            foreach (var entry in entries)
            {
                if (visibleIndices != null && !visibleIndices.Contains(entry.Index))
                {
                    continue;
                }

                if (!visibleBadges.TryGetValue(handle, out var badges))
                {
                    badges = new List<OverlayBadge>();
                    visibleBadges[handle] = badges;
                }

                badges.Add(new OverlayBadge(entry.Label, prefix.Length, entry.Rect, IsGrid: false));
                unionBounds[handle] = unionBounds.TryGetValue(handle, out var union)
                    ? Union(union, entry.Rect)
                    : entry.Rect;
            }
        }

        var shown = new HashSet<IntPtr>();
        var ok = true;
        foreach (var (handle, badges) in visibleBadges)
        {
            if (badges.Count == 0 || !unionBounds.TryGetValue(handle, out var bounds))
            {
                continue;
            }

            var monitor = _cachedMonitors[handle];
            var overlay = GetOrCreateOverlay(handle);
            if (!overlay.IsValid
                || !overlay.TryRender(bounds, badges, cells: null, dim: false, monitor.DpiScaleX, monitor.DpiScaleY))
            {
                ok = false;
                continue;
            }

            shown.Add(handle);
        }

        RemoveUnshown(shown);
        return ok;
    }

    public bool ShowGrid(
        MonitorInfo monitor,
        IReadOnlyList<GridCell> cells,
        string prefix,
        IReadOnlySet<int>? visibleIndices = null,
        double badgeScale = 1.0)
    {
        var badges = CreateGridBadges(cells, prefix, visibleIndices, monitor, badgeScale);
        var overlay = GetOrCreateOverlay(monitor.Handle);
        var ok = overlay.IsValid
            && overlay.TryRender(monitor.Bounds, badges, cells, dim: true, monitor.DpiScaleX, monitor.DpiScaleY);
        var shown = new HashSet<IntPtr>();
        if (ok)
        {
            shown.Add(monitor.Handle);
        }

        RemoveUnshown(shown);
        return ok;
    }

    public bool ShowNudge(
        MonitorInfo monitor,
        PixelRect cellBounds,
        IReadOnlyList<GridCell> subgridCells,
        string prefix,
        IReadOnlySet<int>? visibleIndices,
        NudgeHud hud,
        double badgeScale = 1.0)
    {
        var badges = CreateGridBadges(subgridCells, prefix, visibleIndices, monitor, badgeScale);
        var bounds = NudgeHudLayout.OverlayBounds(cellBounds, hud.BadgeRect);
        var overlay = GetOrCreateOverlay(monitor.Handle);
        var ok = overlay.IsValid
            && overlay.TryRender(bounds, badges, subgridCells, dim: false, monitor.DpiScaleX, monitor.DpiScaleY, hud);
        var shown = new HashSet<IntPtr>();
        if (ok)
        {
            shown.Add(monitor.Handle);
        }

        RemoveUnshown(shown);
        return ok;
    }

    public void HideAll()
    {
        foreach (var overlay in _overlays.Values)
        {
            overlay.Dispose();
        }

        _overlays.Clear();
        _cachedTargets = null;
        _cachedLabels = null;
        _cachedMonitors = null;
        _cachedBadges = null;
        _cachedBadgeScale = 1.0;
    }

    public void Dispose()
    {
        HideAll();
    }

    private static List<OverlayBadge> CreateGridBadges(
        IReadOnlyList<GridCell> cells,
        string prefix,
        IReadOnlySet<int>? visibleIndices,
        MonitorInfo monitor,
        double badgeScale)
    {
        var badges = new List<OverlayBadge>();
        for (var i = 0; i < cells.Count; i++)
        {
            if (visibleIndices != null && !visibleIndices.Contains(i))
            {
                continue;
            }

            var cell = cells[i];
            var (width, height) = GridBadgeSize(cell.Label, monitor, badgeScale);
            var rect = new PixelRect(
                cell.Bounds.X + Math.Max(0, (cell.Bounds.Width - width) / 2),
                cell.Bounds.Y + Math.Max(0, (cell.Bounds.Height - height) / 2),
                width,
                height);
            badges.Add(new OverlayBadge(cell.Label, prefix.Length, rect, IsGrid: true));
        }

        return badges;
    }

    private void EnsureHintLayout(IReadOnlyList<HintTarget> targets, IReadOnlyList<string> labels, double badgeScale)
    {
        if (ReferenceEquals(_cachedTargets, targets)
            && ReferenceEquals(_cachedLabels, labels)
            && _cachedMonitors != null
            && _cachedBadges != null
            && Math.Abs(_cachedBadgeScale - badgeScale) < 0.0001)
        {
            return;
        }

        var monitorsByHandle = new Dictionary<IntPtr, MonitorInfo>();
        var occupied = new Dictionary<IntPtr, List<PixelRect>>();
        var badgesByHandle = new Dictionary<IntPtr, List<HintBadgeLayout>>();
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
                badgesByHandle[monitor.Handle] = new List<HintBadgeLayout>();
            }

            var (width, height) = HintBadgeSize(label, monitor, badgeScale);
            var badgeRect = BadgePlacer.Place(target.Bounds, width, height, monitor.Bounds, occupied[monitor.Handle]);
            occupied[monitor.Handle].Add(badgeRect);
            badgesByHandle[monitor.Handle].Add(new HintBadgeLayout(i, label, badgeRect));
        }

        _cachedTargets = targets;
        _cachedLabels = labels;
        _cachedMonitors = monitorsByHandle;
        _cachedBadges = badgesByHandle;
        _cachedBadgeScale = badgeScale;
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

    private static PixelRect Union(PixelRect a, PixelRect b)
    {
        var left = Math.Min(a.X, b.X);
        var top = Math.Min(a.Y, b.Y);
        var right = Math.Max(a.Right, b.Right);
        var bottom = Math.Max(a.Bottom, b.Bottom);
        return new PixelRect(left, top, right - left, bottom - top);
    }

    private static (int Width, int Height) HintBadgeSize(string label, MonitorInfo monitor, double badgeScale) => (
        (int)Math.Ceiling((9 * label.Length + 12) * monitor.DpiScaleX * badgeScale),
        (int)Math.Ceiling(19 * monitor.DpiScaleY * badgeScale));

    private static (int Width, int Height) GridBadgeSize(string label, MonitorInfo monitor, double badgeScale) => (
        (int)Math.Ceiling((10 * label.Length + 16) * monitor.DpiScaleX * badgeScale),
        (int)Math.Ceiling(24 * monitor.DpiScaleY * badgeScale));

    private sealed record HintBadgeLayout(int Index, string Label, PixelRect Rect);
}
