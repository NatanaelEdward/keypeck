using KeyPeck.Core;
using KeyPeck.Native;

namespace KeyPeck;

internal sealed class ActionExecutor
{
    public Task ExecuteAsync(HintTarget target, bool isForeground, bool rightClick = false, bool singleClick = false) =>
        Task.Factory.StartNew(
            () => Execute(target, isForeground, rightClick, singleClick),
            CancellationToken.None,
            TaskCreationOptions.LongRunning,
            TaskScheduler.Default);

    public void Scroll(bool down)
    {
        try
        {
            var foreground = NativeMethods.GetForegroundWindow();
            if (foreground == IntPtr.Zero)
            {
                return;
            }

            var restoreCursor = false;
            NativeMethods.GetCursorPos(out var original);
            if (NativeMethods.GetWindowRect(foreground, out var rect)
                && !(original.X >= rect.Left && original.X < rect.Right && original.Y >= rect.Top && original.Y < rect.Bottom))
            {
                NativeMethods.SetCursorPos(rect.Left + (rect.Right - rect.Left) / 2, rect.Top + (rect.Bottom - rect.Top) / 2);
                restoreCursor = true;
            }

            NativeMethods.MouseWheel(down ? -120 : 120);
            if (restoreCursor)
            {
                Thread.Sleep(40);
                NativeMethods.SetCursorPos(original.X, original.Y);
            }
        }
        catch
        {
        }
    }

    public void Navigate(bool back)
    {
        try
        {
            NativeMethods.SendKeyCombo(
                (ushort)NativeMethods.VK_MENU,
                (ushort)(back ? NativeMethods.VK_LEFT : NativeMethods.VK_RIGHT));
        }
        catch
        {
        }
    }

    public Task FocusFirstInputAsync() =>
        Task.Factory.StartNew(
            FocusFirstInput,
            CancellationToken.None,
            TaskCreationOptions.LongRunning,
            TaskScheduler.Default);

    private static void FocusFirstInput()
    {
        var foreground = NativeMethods.GetForegroundWindow();
        if (foreground == IntPtr.Zero)
        {
            return;
        }

        var virtualScreen = Monitors.GetVirtualScreen();
        using var uia = UiaClient.TryCreate();
        if (uia == null)
        {
            return;
        }

        IntPtr root = IntPtr.Zero;
        IntPtr cache = IntPtr.Zero;
        IntPtr condition = IntPtr.Zero;
        IntPtr elements = IntPtr.Zero;
        try
        {
            root = uia.ElementFromHandle(foreground);
            if (root == IntPtr.Zero)
            {
                return;
            }

            cache = uia.CreateCacheRequest();
            if (cache == IntPtr.Zero)
            {
                return;
            }

            UiaClient.CacheAddProperty(cache, UIA_PropertyIds.UIA_ControlTypePropertyId);
            UiaClient.CacheAddProperty(cache, UIA_PropertyIds.UIA_BoundingRectanglePropertyId);
            UiaClient.CacheAddProperty(cache, UIA_PropertyIds.UIA_IsEnabledPropertyId);
            UiaClient.CacheAddProperty(cache, UIA_PropertyIds.UIA_IsOffscreenPropertyId);
            UiaClient.CacheSetElementMode(cache, AutomationElementMode.AutomationElementMode_None);

            foreach (var controlTypeId in new[] { UIA_ControlTypeIds.UIA_EditControlTypeId, UIA_ControlTypeIds.UIA_ComboBoxControlTypeId })
            {
                condition = uia.CreatePropertyCondition(UIA_PropertyIds.UIA_ControlTypePropertyId, controlTypeId);
                elements = condition == IntPtr.Zero
                    ? IntPtr.Zero
                    : UiaClient.FindAllBuildCache(root, TreeScope.TreeScope_Descendants, condition, cache);
                if (elements == IntPtr.Zero)
                {
                    ComRelease.Release(condition);
                    condition = IntPtr.Zero;
                    continue;
                }

                var bestScore = int.MaxValue;
                var clickX = 0;
                var clickY = 0;
                var count = UiaClient.GetArrayLength(elements);
                for (var i = 0; i < count; i++)
                {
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

                        var rect = UiaClient.GetCachedBoundingRectangle(element);
                        var bounds = new PixelRect(rect.Left, rect.Top, rect.Right - rect.Left, rect.Bottom - rect.Top);
                        if (bounds.Width < 4 || bounds.Height < 4 || !bounds.Intersects(virtualScreen))
                        {
                            continue;
                        }

                        var clickPoint = UiaScanner.FindVisibleClickPoint(foreground, bounds, virtualScreen);
                        if (clickPoint == null)
                        {
                            continue;
                        }

                        var score = bounds.Y * 10000 + bounds.X;
                        if (score < bestScore)
                        {
                            bestScore = score;
                            clickX = clickPoint.Value.X;
                            clickY = clickPoint.Value.Y;
                        }
                    }
                    catch
                    {
                    }
                    finally
                    {
                        ComRelease.Release(element);
                    }
                }

                ComRelease.Release(elements);
                elements = IntPtr.Zero;
                ComRelease.Release(condition);
                condition = IntPtr.Zero;

                if (bestScore != int.MaxValue)
                {
                    NativeMethods.LeftClick(clickX, clickY);
                    return;
                }
            }
        }
        catch
        {
        }
        finally
        {
            ComRelease.Release(elements);
            ComRelease.Release(condition);
            ComRelease.Release(cache);
            ComRelease.Release(root);
        }
    }

    private static void Execute(HintTarget target, bool isForeground, bool rightClick, bool singleClick)
    {
        try
        {
            if (target.ControlTypeName == "DesktopIcon")
            {
                if (rightClick)
                {
                    NativeMethods.RightClick(target.ClickX, target.ClickY);
                }
                else if (singleClick)
                {
                    NativeMethods.LeftClick(target.ClickX, target.ClickY);
                }
                else
                {
                    NativeMethods.DoubleClick(target.ClickX, target.ClickY);
                }

                return;
            }

            var hit = NativeMethods.WindowFromPoint(new NativeMethods.POINT { X = target.ClickX, Y = target.ClickY });
            if (hit == IntPtr.Zero || NativeMethods.GetAncestor(hit, NativeMethods.GA_ROOT) != target.WindowHandle)
            {
                return;
            }

            if (rightClick)
            {
                NativeMethods.RightClick(target.ClickX, target.ClickY);
                return;
            }

            if (singleClick)
            {
                NativeMethods.LeftClick(target.ClickX, target.ClickY);
                return;
            }

            if ((target.ControlTypeName is "ListItem" or "DataItem") && IsExplorerWindow(target.WindowHandle))
            {
                NativeMethods.DoubleClick(target.ClickX, target.ClickY);
                return;
            }

            if (!isForeground)
            {
                NativeMethods.LeftClick(target.ClickX, target.ClickY);
                return;
            }

            if (target.ControlTypeName is "Edit" or "ComboBox" or "DataItem")
            {
                NativeMethods.LeftClick(target.ClickX, target.ClickY);
                return;
            }

            if (TryPatternAction(target.ClickX, target.ClickY))
            {
                return;
            }

            NativeMethods.LeftClick(target.ClickX, target.ClickY);
        }
        catch
        {
        }
    }

    private static bool IsExplorerWindow(IntPtr hwnd)
    {
        var className = NativeMethods.GetClassName(hwnd);
        return className is "CabinetWClass" or "ExploreWClass";
    }

    private static bool TryPatternAction(int x, int y)
    {
        using var uia = UiaClient.TryCreate();
        if (uia == null)
        {
            return false;
        }

        IntPtr element = IntPtr.Zero;
        try
        {
            element = uia.ElementFromPoint(x, y);
            if (element == IntPtr.Zero || UiaClient.GetCurrentIsEnabled(element) == 0)
            {
                return false;
            }

            var pattern = UiaClient.GetCurrentPattern(element, UIA_PatternIds.UIA_InvokePatternId);
            if (pattern != IntPtr.Zero)
            {
                try
                {
                    return UiaClient.Invoke(pattern);
                }
                finally
                {
                    ComRelease.Release(pattern);
                }
            }

            pattern = UiaClient.GetCurrentPattern(element, UIA_PatternIds.UIA_TogglePatternId);
            if (pattern != IntPtr.Zero)
            {
                try
                {
                    return UiaClient.Toggle(pattern);
                }
                finally
                {
                    ComRelease.Release(pattern);
                }
            }

            pattern = UiaClient.GetCurrentPattern(element, UIA_PatternIds.UIA_SelectionItemPatternId);
            if (pattern != IntPtr.Zero)
            {
                try
                {
                    return UiaClient.Select(pattern);
                }
                finally
                {
                    ComRelease.Release(pattern);
                }
            }

            pattern = UiaClient.GetCurrentPattern(element, UIA_PatternIds.UIA_ExpandCollapsePatternId);
            if (pattern != IntPtr.Zero)
            {
                try
                {
                    var state = UiaClient.GetExpandCollapseState(pattern);
                    if (state == ExpandCollapseState.ExpandCollapseState_Collapsed)
                    {
                        return UiaClient.Expand(pattern);
                    }

                    if (state == ExpandCollapseState.ExpandCollapseState_Expanded)
                    {
                        return UiaClient.Collapse(pattern);
                    }
                }
                finally
                {
                    ComRelease.Release(pattern);
                }
            }

            return false;
        }
        catch
        {
            return false;
        }
        finally
        {
            ComRelease.Release(element);
        }
    }
}
