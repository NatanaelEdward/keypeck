using KeyPeck.Core;
using KeyPeck.Native;

namespace KeyPeck;

internal sealed class UiaScanner
{
    private const int MaxTargets = 600;
    private const int MaxConcurrentScans = 3;
    private const int ChromiumRetryDelayMs = 150;

    private static readonly int[] ActionableTypeIds =
    {
        UIA_ControlTypeIds.UIA_ButtonControlTypeId,
        UIA_ControlTypeIds.UIA_HyperlinkControlTypeId,
        UIA_ControlTypeIds.UIA_TabItemControlTypeId,
        UIA_ControlTypeIds.UIA_MenuItemControlTypeId,
        UIA_ControlTypeIds.UIA_CheckBoxControlTypeId,
        UIA_ControlTypeIds.UIA_RadioButtonControlTypeId,
        UIA_ControlTypeIds.UIA_ComboBoxControlTypeId,
        UIA_ControlTypeIds.UIA_EditControlTypeId,
        UIA_ControlTypeIds.UIA_ListItemControlTypeId,
        UIA_ControlTypeIds.UIA_TreeItemControlTypeId,
        UIA_ControlTypeIds.UIA_SplitButtonControlTypeId,
        UIA_ControlTypeIds.UIA_DataItemControlTypeId,
        UIA_ControlTypeIds.UIA_SliderControlTypeId,
        UIA_ControlTypeIds.UIA_SpinnerControlTypeId,
        UIA_ControlTypeIds.UIA_HeaderItemControlTypeId,
    };

    private static readonly int[] ActionablePatternPropertyIds =
    {
        UIA_PropertyIds.UIA_IsInvokePatternAvailablePropertyId,
        UIA_PropertyIds.UIA_IsTogglePatternAvailablePropertyId,
        UIA_PropertyIds.UIA_IsSelectionItemPatternAvailablePropertyId,
        UIA_PropertyIds.UIA_IsExpandCollapsePatternAvailablePropertyId,
    };

    private readonly Func<AppSettings> _getSettings;
    private readonly WindowQuarantine _quarantine;
    private readonly object _scanLock = new();
    private int _activeScans;

    public UiaScanner(Func<AppSettings> getSettings, WindowQuarantine? quarantine = null)
    {
        _getSettings = getSettings;
        _quarantine = quarantine ?? new WindowQuarantine();
    }

    public void Quarantine(IntPtr hwnd)
    {
        if (hwnd != IntPtr.Zero)
        {
            _quarantine.Quarantine(hwnd.ToInt64(), Environment.TickCount64);
        }
    }

    public Task<IReadOnlyList<HintTarget>?> ScanAsync(
        IntPtr foregroundHwnd,
        CancellationToken ct,
        Action<IntPtr>? onWindow = null)
    {
        lock (_scanLock)
        {
            if (_activeScans >= MaxConcurrentScans)
            {
                return Task.FromResult<IReadOnlyList<HintTarget>?>(null);
            }

            _activeScans++;
        }

        return Task.Factory.StartNew<IReadOnlyList<HintTarget>?>(
            () =>
            {
                try
                {
                    ct.ThrowIfCancellationRequested();
                    return Scan(foregroundHwnd, ct, onWindow);
                }
                finally
                {
                    // A hung provider holds its worker and slot until the UIA call returns; the cap
                    // makes later scans fall back to grid instead of piling up blocked threads.
                    lock (_scanLock)
                    {
                        _activeScans--;
                    }
                }
            },
            CancellationToken.None,
            TaskCreationOptions.LongRunning,
            TaskScheduler.Default);
    }

    private IReadOnlyList<HintTarget> Scan(
        IntPtr foregroundHwnd,
        CancellationToken ct,
        Action<IntPtr>? onWindow)
    {
        var settings = _getSettings();
        _quarantine.Prune(Environment.TickCount64);
        var virtualScreen = Monitors.GetVirtualScreen();
        var windows = EnumerateWindows(foregroundHwnd, settings, virtualScreen);
        var regularTargets = new List<HintTarget>();
        var taskbarTargets = new List<HintTarget>();

        using (var uia = UiaClient.TryCreate())
        {
            if (uia != null)
            {
                var conditions = new List<IntPtr>();
                IntPtr cache = IntPtr.Zero;
                IntPtr explorerCache = IntPtr.Zero;
                try
                {
                    IntPtr targetCondition;
                    try
                    {
                        var controlCondition = AddCondition(conditions, uia.CreatePropertyCondition(UIA_PropertyIds.UIA_IsControlElementPropertyId, true));
                        var typeCondition = IntPtr.Zero;
                        foreach (var typeId in ActionableTypeIds)
                        {
                            var condition = AddCondition(conditions, uia.CreatePropertyCondition(UIA_PropertyIds.UIA_ControlTypePropertyId, typeId));
                            typeCondition = typeCondition == IntPtr.Zero
                                ? condition
                                : AddCondition(conditions, uia.CreateOrCondition(typeCondition, condition));
                        }

                        foreach (var propertyId in ActionablePatternPropertyIds)
                        {
                            var condition = AddCondition(conditions, uia.CreatePropertyCondition(propertyId, true));
                            typeCondition = typeCondition == IntPtr.Zero
                                ? condition
                                : AddCondition(conditions, uia.CreateOrCondition(typeCondition, condition));
                        }

                        targetCondition = AddCondition(conditions, uia.CreateAndCondition(controlCondition, typeCondition));
                        if (targetCondition == IntPtr.Zero)
                        {
                            throw new InvalidOperationException("Could not create the UI Automation target condition.");
                        }

                        cache = uia.CreateCacheRequest();
                        if (cache == IntPtr.Zero)
                        {
                            throw new InvalidOperationException("Could not create a UI Automation cache request.");
                        }

                        UiaClient.CacheAddProperty(cache, UIA_PropertyIds.UIA_ControlTypePropertyId);
                        UiaClient.CacheAddProperty(cache, UIA_PropertyIds.UIA_NamePropertyId);
                        UiaClient.CacheAddProperty(cache, UIA_PropertyIds.UIA_BoundingRectanglePropertyId);
                        UiaClient.CacheAddProperty(cache, UIA_PropertyIds.UIA_IsEnabledPropertyId);
                        UiaClient.CacheAddProperty(cache, UIA_PropertyIds.UIA_IsOffscreenPropertyId);
                        UiaClient.CacheSetElementMode(cache, AutomationElementMode.AutomationElementMode_None);
                    }
                    catch (Exception ex) when (ex is not OperationCanceledException)
                    {
                        // Abort the whole UIA scan so the controller falls back to grid instead of
                        // showing a partial desktop-icon-only result.
                        if (DebugLog.Enabled)
                        {
                            DebugLog.Write("UIA scan setup failed: " + ex.GetType().Name);
                        }

                        throw new InvalidOperationException("Could not set up the UI Automation scan.", ex);
                    }

                    foreach (var window in windows)
                    {
                        ct.ThrowIfCancellationRequested();
                        if (regularTargets.Count + taskbarTargets.Count >= MaxTargets)
                        {
                            break;
                        }

                        onWindow?.Invoke(window.Handle);
                        var isExplorer = window.ClassName is "CabinetWClass" or "ExploreWClass";
                        if (isExplorer && explorerCache == IntPtr.Zero)
                        {
                            explorerCache = CreateExplorerCache(uia);
                        }

                        IntPtr root = IntPtr.Zero;
                        IntPtr elements = IntPtr.Zero;
                        try
                        {
                            var windowCache = isExplorer && explorerCache != IntPtr.Zero ? explorerCache : cache;
                            var count = 0;
                            for (var attempt = 0; ; attempt++)
                            {
                                root = uia.ElementFromHandle(window.Handle);
                                if (root == IntPtr.Zero)
                                {
                                    break;
                                }

                                elements = UiaClient.FindAllBuildCache(
                                    root,
                                    TreeScope.TreeScope_Descendants,
                                    targetCondition,
                                    windowCache);
                                if (elements == IntPtr.Zero)
                                {
                                    break;
                                }

                                count = UiaClient.GetArrayLength(elements);
                                if (count > 0 || attempt > 0 || !IsChromiumWindow(window))
                                {
                                    break;
                                }

                                // Chromium can return an empty tree right after the window appears; retry once on this worker.
                                if (DebugLog.Enabled)
                                {
                                    DebugLog.Write($"Chromium window 0x{window.Handle.ToInt64():X} returned no elements; retrying after {ChromiumRetryDelayMs} ms");
                                }

                                ComRelease.Release(elements);
                                elements = IntPtr.Zero;
                                ComRelease.Release(root);
                                root = IntPtr.Zero;
                                Thread.Sleep(ChromiumRetryDelayMs);
                                ct.ThrowIfCancellationRequested();
                            }

                            if (root == IntPtr.Zero || elements == IntPtr.Zero)
                            {
                                continue;
                            }

                            for (var i = 0; i < count; i++)
                            {
                                if ((i & 0x1F) == 0)
                                {
                                    ct.ThrowIfCancellationRequested();
                                }

                                if (regularTargets.Count + taskbarTargets.Count >= MaxTargets)
                                {
                                    break;
                                }

                                IntPtr element = IntPtr.Zero;
                                try
                                {
                                    element = UiaClient.GetArrayElement(elements, i);
                                    if (element == IntPtr.Zero
                                        || UiaClient.GetCachedIsEnabled(element) == 0
                                        || UiaClient.GetCachedIsOffscreen(element) != 0)
                                    {
                                        continue;
                                    }

                                    if (isExplorer
                                        && TargetPolicy.IsExplorerPropertyCell(
                                            window.ClassName,
                                            UiaClient.GetCachedControlType(element),
                                            UiaClient.GetCachedClassName(element)))
                                    {
                                        // Explorer's per-column property cells are children of the row item;
                                        // hinting them would single-click/select instead of opening the item.
                                        continue;
                                    }

                                    var rect = UiaClient.GetCachedBoundingRectangle(element);
                                    var bounds = new PixelRect(
                                        rect.Left,
                                        rect.Top,
                                        rect.Right - rect.Left,
                                        rect.Bottom - rect.Top);
                                    if (bounds.Width < 4 || bounds.Height < 4 || !bounds.Intersects(virtualScreen))
                                    {
                                        continue;
                                    }

                                    var clickPoint = FindVisibleClickPoint(window.Handle, bounds, virtualScreen);
                                    if (clickPoint == null)
                                    {
                                        continue;
                                    }

                                    var monitorHandle = NativeMethods.MonitorFromPoint(
                                        new NativeMethods.POINT { X = clickPoint.Value.X, Y = clickPoint.Value.Y },
                                        NativeMethods.MONITOR_DEFAULTTONEAREST);

                                    var target = new HintTarget(
                                        window.Handle,
                                        bounds,
                                        clickPoint.Value.X,
                                        clickPoint.Value.Y,
                                        monitorHandle,
                                        window.IsForeground,
                                        ControlTypeName(UiaClient.GetCachedControlType(element)),
                                        UiaClient.GetCachedName(element));

                                    if (TargetPolicy.IsTaskbarWindowClass(window.ClassName))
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
                                finally
                                {
                                    ComRelease.Release(element);
                                }
                            }
                        }
                        catch (OperationCanceledException)
                        {
                            throw;
                        }
                        catch
                        {
                        }
                        finally
                        {
                            ComRelease.Release(elements);
                            ComRelease.Release(root);
                        }
                    }
                }
                finally
                {
                    ComRelease.Release(cache);
                    ComRelease.Release(explorerCache);
                    foreach (var condition in conditions)
                    {
                        ComRelease.Release(condition);
                    }
                }
            }
        }

        onWindow?.Invoke(IntPtr.Zero);
        var remaining = MaxTargets - regularTargets.Count - taskbarTargets.Count;
        var scanDesktopIcons = !settings.OnlyForeground
            || TargetPolicy.IsDesktopShellClass(NativeMethods.GetClassName(foregroundHwnd));
        var desktopTargets = remaining > 0 && scanDesktopIcons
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

    private static IntPtr CreateExplorerCache(UiaClient uia)
    {
        var cache = uia.CreateCacheRequest();
        if (cache == IntPtr.Zero)
        {
            return IntPtr.Zero;
        }

        try
        {
            UiaClient.CacheAddProperty(cache, UIA_PropertyIds.UIA_ControlTypePropertyId);
            UiaClient.CacheAddProperty(cache, UIA_PropertyIds.UIA_NamePropertyId);
            UiaClient.CacheAddProperty(cache, UIA_PropertyIds.UIA_BoundingRectanglePropertyId);
            UiaClient.CacheAddProperty(cache, UIA_PropertyIds.UIA_IsEnabledPropertyId);
            UiaClient.CacheAddProperty(cache, UIA_PropertyIds.UIA_IsOffscreenPropertyId);
            UiaClient.CacheAddProperty(cache, UIA_PropertyIds.UIA_ClassNamePropertyId);
            UiaClient.CacheSetElementMode(cache, AutomationElementMode.AutomationElementMode_None);
            return cache;
        }
        catch
        {
            ComRelease.Release(cache);
            return IntPtr.Zero;
        }
    }

    private static IntPtr AddCondition(List<IntPtr> conditions, IntPtr condition)
    {
        conditions.Add(condition);
        return condition;
    }

    internal static string ControlTypeName(int controlTypeId) => controlTypeId switch
    {
        UIA_ControlTypeIds.UIA_ButtonControlTypeId => "Button",
        UIA_ControlTypeIds.UIA_HyperlinkControlTypeId => "Hyperlink",
        UIA_ControlTypeIds.UIA_TabItemControlTypeId => "TabItem",
        UIA_ControlTypeIds.UIA_MenuItemControlTypeId => "MenuItem",
        UIA_ControlTypeIds.UIA_CheckBoxControlTypeId => "CheckBox",
        UIA_ControlTypeIds.UIA_RadioButtonControlTypeId => "RadioButton",
        UIA_ControlTypeIds.UIA_ComboBoxControlTypeId => "ComboBox",
        UIA_ControlTypeIds.UIA_EditControlTypeId => "Edit",
        UIA_ControlTypeIds.UIA_ListItemControlTypeId => "ListItem",
        UIA_ControlTypeIds.UIA_TreeItemControlTypeId => "TreeItem",
        UIA_ControlTypeIds.UIA_SplitButtonControlTypeId => "SplitButton",
        UIA_ControlTypeIds.UIA_DataItemControlTypeId => "DataItem",
        UIA_ControlTypeIds.UIA_SliderControlTypeId => "Slider",
        UIA_ControlTypeIds.UIA_SpinnerControlTypeId => "Spinner",
        UIA_ControlTypeIds.UIA_HeaderItemControlTypeId => "HeaderItem",
        _ => "Other",
    };

    private List<WindowEntry> EnumerateWindows(IntPtr foregroundHwnd, AppSettings settings, PixelRect virtualScreen)
    {
        var windows = new List<WindowEntry>();
        var occluders = new List<PixelRect>();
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

                if (!TargetPolicy.IsInForegroundOnlyScope(hwnd == foregroundHwnd, settings.OnlyForeground))
                {
                    return true;
                }

                if (_quarantine.IsQuarantined(hwnd.ToInt64(), Environment.TickCount64))
                {
                    if (DebugLog.Enabled)
                    {
                        DebugLog.Write($"Scan skipped quarantined window 0x{hwnd.ToInt64():X} class={NativeMethods.GetClassName(hwnd)}");
                    }

                    return true;
                }

                NativeMethods.GetWindowThreadProcessId(hwnd, out var pid);
                var isOwn = pid == Environment.ProcessId;
                var exStyle = NativeMethods.GetWindowLongPtr(hwnd, NativeMethods.GWL_EXSTYLE).ToInt64();
                if ((exStyle & NativeMethods.WS_EX_TRANSPARENT) == 0)
                {
                    var covered = false;
                    foreach (var occluder in occluders)
                    {
                        if (bounds.X >= occluder.X && bounds.Y >= occluder.Y
                            && bounds.Right <= occluder.Right && bounds.Bottom <= occluder.Bottom)
                        {
                            covered = true;
                            break;
                        }
                    }

                    if (!covered)
                    {
                        occluders.Add(bounds);
                    }
                    else if (hwnd != foregroundHwnd)
                    {
                        return true;
                    }
                }

                // Own-window overlays (Settings/Help) still occlude background targets, but are never targets.
                if (isOwn)
                {
                    return true;
                }

                var appPid = ProcessResolver.ResolveAppProcessId(hwnd, (int)pid);
                var processName = ProcessNames.GetName(appPid);
                if (settings.ShouldSkipProcess(processName))
                {
                    return true;
                }

                var className = NativeMethods.GetClassName(hwnd);
                if (className is "Progman" or "WorkerW")
                {
                    return true;
                }

                windows.Add(new WindowEntry(hwnd, currentZ, className, hwnd == foregroundHwnd, processName));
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
            var priorityA = TargetPolicy.WindowSortPriority(a.IsForeground, a.ClassName);
            var priorityB = TargetPolicy.WindowSortPriority(b.IsForeground, b.ClassName);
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

    private static bool IsChromiumWindow(WindowEntry window) =>
        window.ClassName is "Chrome_WidgetWin_1" or "Chrome_WidgetWin_0"
        || window.ProcessName is "chrome" or "msedge" or "msedgewebview2" or "electron" or "webview2";

    private sealed record WindowEntry(IntPtr Handle, int ZOrder, string ClassName, bool IsForeground, string ProcessName);
}
