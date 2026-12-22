using Interop.UIAutomationClient;
using VimiumDesktop.Core;
using VimiumDesktop.Native;

namespace VimiumDesktop;

internal sealed class UiaScanner
{
    private const int MaxTargets = 600;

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
    };

    private readonly Func<AppSettings> _getSettings;
    private int _scanning;

    public UiaScanner(Func<AppSettings> getSettings)
    {
        _getSettings = getSettings;
    }

    public Task<IReadOnlyList<HintTarget>> ScanAsync(IntPtr foregroundHwnd, CancellationToken ct)
    {
        if (Interlocked.CompareExchange(ref _scanning, 1, 0) != 0)
        {
            return Task.FromResult<IReadOnlyList<HintTarget>>(Array.Empty<HintTarget>());
        }

        return Task.Factory.StartNew(
            () =>
            {
                try
                {
                    ct.ThrowIfCancellationRequested();
                    return Scan(foregroundHwnd, ct);
                }
                finally
                {
                    Volatile.Write(ref _scanning, 0);
                }
            },
            CancellationToken.None,
            TaskCreationOptions.LongRunning,
            TaskScheduler.Default);
    }

    private IReadOnlyList<HintTarget> Scan(IntPtr foregroundHwnd, CancellationToken ct)
    {
        var settings = _getSettings();
        var virtualScreen = Monitors.GetVirtualScreen();
        var windows = EnumerateWindows(foregroundHwnd, settings, virtualScreen);
        var regularTargets = new List<HintTarget>();
        var taskbarTargets = new List<HintTarget>();

        IUIAutomation? uia = null;
        IUIAutomationCondition? controlCondition = null;
        IUIAutomationCondition? typeCondition = null;
        IUIAutomationCondition? targetCondition = null;
        IUIAutomationCondition[]? typeConditions = null;
        IUIAutomationCacheRequest? cache = null;

        try
        {
            uia = new CUIAutomation();
            controlCondition = uia.CreatePropertyCondition(UIA_PropertyIds.UIA_IsControlElementPropertyId, true);
            typeConditions = new IUIAutomationCondition[ActionableTypeIds.Length];
            for (var i = 0; i < ActionableTypeIds.Length; i++)
            {
                typeConditions[i] = uia.CreatePropertyCondition(UIA_PropertyIds.UIA_ControlTypePropertyId, ActionableTypeIds[i]);
            }

            typeCondition = uia.CreateOrConditionFromArray(typeConditions);
            targetCondition = uia.CreateAndCondition(controlCondition, typeCondition);

            cache = uia.CreateCacheRequest();
            cache.AddProperty(UIA_PropertyIds.UIA_ControlTypePropertyId);
            cache.AddProperty(UIA_PropertyIds.UIA_BoundingRectanglePropertyId);
            cache.AddProperty(UIA_PropertyIds.UIA_IsEnabledPropertyId);
            cache.AddProperty(UIA_PropertyIds.UIA_IsOffscreenPropertyId);
            cache.AutomationElementMode = AutomationElementMode.AutomationElementMode_None;

            foreach (var window in windows)
            {
                ct.ThrowIfCancellationRequested();
                if (regularTargets.Count + taskbarTargets.Count >= MaxTargets)
                {
                    break;
                }

                IUIAutomationElement? root = null;
                IUIAutomationElementArray? elements = null;
                try
                {
                    root = uia.ElementFromHandle(window.Handle);
                    if (root == null)
                    {
                        continue;
                    }

                    elements = root.FindAllBuildCache(TreeScope.TreeScope_Descendants, targetCondition, cache);
                    if (elements == null)
                    {
                        continue;
                    }

                    var count = elements.Length;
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

                        IUIAutomationElement? element = null;
                        try
                        {
                            element = elements.GetElement(i);
                            if (element == null || element.CachedIsEnabled == 0 || element.CachedIsOffscreen != 0)
                            {
                                continue;
                            }

                            var rect = element.CachedBoundingRectangle;
                            var bounds = new PixelRect(
                                rect.left,
                                rect.top,
                                rect.right - rect.left,
                                rect.bottom - rect.top);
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
                                ControlTypeName(element.CachedControlType));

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
        catch (OperationCanceledException)
        {
            throw;
        }
        catch
        {
        }
        finally
        {
            ComRelease.Release(cache);
            ComRelease.Release(targetCondition);
            ComRelease.Release(typeCondition);
            if (typeConditions != null)
            {
                foreach (var condition in typeConditions)
                {
                    ComRelease.Release(condition);
                }
            }

            ComRelease.Release(controlCondition);
            ComRelease.Release(uia);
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

    private static string ControlTypeName(int controlTypeId) => controlTypeId switch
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
        _ => "Other",
    };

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
