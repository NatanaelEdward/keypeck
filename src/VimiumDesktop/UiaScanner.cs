using System.Windows.Automation;
using VimiumDesktop.Core;
using VimiumDesktop.Native;

namespace VimiumDesktop;

internal sealed class UiaScanner
{
    private const int MaxTargets = 600;

    private static readonly ControlType[] ActionableTypes =
    {
        ControlType.Button,
        ControlType.Hyperlink,
        ControlType.TabItem,
        ControlType.MenuItem,
        ControlType.CheckBox,
        ControlType.RadioButton,
        ControlType.ComboBox,
        ControlType.Edit,
        ControlType.ListItem,
        ControlType.TreeItem,
        ControlType.SplitButton,
        ControlType.DataItem,
    };

    private static readonly Condition TargetCondition = BuildCondition();
    private readonly Func<AppSettings> _getSettings;

    public UiaScanner(Func<AppSettings> getSettings)
    {
        _getSettings = getSettings;
    }

    public Task<IReadOnlyList<HintTarget>> ScanAsync(IntPtr foregroundHwnd, CancellationToken ct) =>
        Task.Run<IReadOnlyList<HintTarget>>(() => Scan(foregroundHwnd, ct), ct);

    private static Condition BuildCondition()
    {
        var typeConditions = ActionableTypes
            .Select(type => (Condition)new PropertyCondition(AutomationElement.ControlTypeProperty, type))
            .ToArray();
        return new AndCondition(
            new PropertyCondition(AutomationElement.IsControlElementProperty, true),
            new OrCondition(typeConditions));
    }

    private IReadOnlyList<HintTarget> Scan(IntPtr foregroundHwnd, CancellationToken ct)
    {
        var settings = _getSettings();
        var virtualScreen = Monitors.GetVirtualScreen();
        var windows = EnumerateWindows(foregroundHwnd, settings, virtualScreen);
        var regularTargets = new List<HintTarget>();
        var taskbarTargets = new List<HintTarget>();

        foreach (var window in windows)
        {
            ct.ThrowIfCancellationRequested();
            if (regularTargets.Count + taskbarTargets.Count >= MaxTargets)
            {
                break;
            }

            AutomationElement root;
            try
            {
                root = AutomationElement.FromHandle(window.Handle);
            }
            catch
            {
                continue;
            }

            AutomationElementCollection elements;
            try
            {
                elements = root.FindAll(TreeScope.Descendants, TargetCondition);
            }
            catch
            {
                continue;
            }

            var inspected = 0;
            foreach (AutomationElement element in elements)
            {
                if ((++inspected & 0x1F) == 0)
                {
                    ct.ThrowIfCancellationRequested();
                }

                if (regularTargets.Count + taskbarTargets.Count >= MaxTargets)
                {
                    break;
                }

                try
                {
                    if (!element.Current.IsEnabled || element.Current.IsOffscreen)
                    {
                        continue;
                    }

                    var rect = element.Current.BoundingRectangle;
                    if (!double.IsFinite(rect.X) || !double.IsFinite(rect.Y)
                        || !double.IsFinite(rect.Width) || !double.IsFinite(rect.Height)
                        || rect.Width < 4 || rect.Height < 4)
                    {
                        continue;
                    }

                    var bounds = new PixelRect(
                        (int)Math.Floor(rect.X),
                        (int)Math.Floor(rect.Y),
                        (int)Math.Ceiling(rect.Width),
                        (int)Math.Ceiling(rect.Height));
                    if (!bounds.Intersects(virtualScreen))
                    {
                        continue;
                    }

                    var clickPoint = FindVisibleClickPoint(window.Handle, bounds, virtualScreen);
                    if (clickPoint == null)
                    {
                        continue;
                    }

                    var controlType = element.Current.ControlType.ProgrammaticName.Replace("ControlType.", string.Empty);
                    var name = element.Current.Name ?? string.Empty;
                    var monitorHandle = NativeMethods.MonitorFromPoint(
                        new NativeMethods.POINT { X = clickPoint.Value.X, Y = clickPoint.Value.Y },
                        NativeMethods.MONITOR_DEFAULTTONEAREST);

                    var target = new HintTarget(
                        element,
                        window.Handle,
                        bounds,
                        clickPoint.Value.X,
                        clickPoint.Value.Y,
                        monitorHandle,
                        window.IsForeground,
                        controlType,
                        name);
                    if (window.ClassName == "Shell_TrayWnd")
                    {
                        taskbarTargets.Add(target);
                    }
                    else
                    {
                        regularTargets.Add(target);
                    }
                }
                catch
                {
                    // The element disappeared or its provider failed; skip it.
                }
            }
        }

        var remaining = MaxTargets - regularTargets.Count - taskbarTargets.Count;
        var desktopTargets = remaining > 0
            ? DesktopIconScanner.Scan(foregroundHwnd, settings, virtualScreen, remaining, ct)
            : new List<HintTarget>();
        var desktopIsForeground = desktopTargets.Count > 0 && desktopTargets[0].IsForeground;

        var targets = new List<HintTarget>(regularTargets.Count + taskbarTargets.Count + desktopTargets.Count);
        if (desktopIsForeground)
        {
            targets.AddRange(desktopTargets);
        }

        targets.AddRange(regularTargets);
        if (!desktopIsForeground)
        {
            targets.AddRange(desktopTargets);
        }

        targets.AddRange(taskbarTargets);
        return targets;
    }

    private static List<WindowEntry> EnumerateWindows(IntPtr foregroundHwnd, AppSettings settings, PixelRect virtualScreen)
    {
        var windows = new List<WindowEntry>();
        var zOrder = 0;
        NativeMethods.EnumWindowsProc callback = (hwnd, _) =>
        {
            var currentZ = zOrder++;
            try
            {
                if (!NativeMethods.IsWindowVisible(hwnd) || NativeMethods.IsIconic(hwnd) || NativeMethods.IsCloaked(hwnd))
                {
                    return true;
                }

                if (!NativeMethods.GetWindowRect(hwnd, out var rect))
                {
                    return true;
                }

                var bounds = new PixelRect(rect.Left, rect.Top, rect.Right - rect.Left, rect.Bottom - rect.Top);
                if (bounds.Width < 8 || bounds.Height < 8 || !bounds.Intersects(virtualScreen))
                {
                    return true;
                }

                NativeMethods.GetWindowThreadProcessId(hwnd, out var pid);
                if (pid == Environment.ProcessId)
                {
                    return true;
                }

                var processName = ProcessNames.GetName((int)pid);
                if (settings.ShouldSkipProcess(processName))
                {
                    return true;
                }

                var className = NativeMethods.GetClassName(hwnd);
                if (className is "Progman" or "WorkerW")
                {
                    return true;
                }

                windows.Add(new WindowEntry(hwnd, currentZ, className, hwnd == foregroundHwnd));
            }
            catch
            {
            }

            return true;
        };

        NativeMethods.EnumWindows(callback, IntPtr.Zero);
        GC.KeepAlive(callback);

        windows.Sort((a, b) =>
        {
            var priorityA = a.IsForeground ? 0 : a.ClassName == "Shell_TrayWnd" ? 2 : 1;
            var priorityB = b.IsForeground ? 0 : b.ClassName == "Shell_TrayWnd" ? 2 : 1;
            return priorityA != priorityB ? priorityA.CompareTo(priorityB) : a.ZOrder.CompareTo(b.ZOrder);
        });

        return windows;
    }

    internal static (int X, int Y)? FindVisibleClickPoint(IntPtr targetHwnd, PixelRect rect, PixelRect virtualScreen)
    {
        var points = new[]
        {
            (rect.X + rect.Width / 2, rect.Y + rect.Height / 2),
            (rect.X + rect.Width / 4, rect.Y + rect.Height / 4),
            (rect.X + rect.Width * 3 / 4, rect.Y + rect.Height / 4),
            (rect.X + rect.Width / 4, rect.Y + rect.Height * 3 / 4),
            (rect.X + rect.Width * 3 / 4, rect.Y + rect.Height * 3 / 4),
        };

        foreach (var (x, y) in points)
        {
            if (!virtualScreen.Contains(x, y))
            {
                continue;
            }

            var hit = NativeMethods.WindowFromPoint(new NativeMethods.POINT { X = x, Y = y });
            if (hit == IntPtr.Zero)
            {
                continue;
            }

            if (NativeMethods.GetAncestor(hit, NativeMethods.GA_ROOT) == targetHwnd)
            {
                return (x, y);
            }
        }

        return null;
    }

    private sealed record WindowEntry(IntPtr Handle, int ZOrder, string ClassName, bool IsForeground);
}
