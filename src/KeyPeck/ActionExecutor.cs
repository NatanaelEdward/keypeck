using Interop.UIAutomationClient;
using KeyPeck.Core;
using KeyPeck.Native;

namespace KeyPeck;

internal sealed class ActionExecutor
{
    public Task ExecuteAsync(HintTarget target, bool isForeground, bool rightClick = false) =>
        Task.Factory.StartNew(
            () => Execute(target, isForeground, rightClick),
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
        IUIAutomation? uia = null;
        IUIAutomationElement? root = null;
        IUIAutomationCacheRequest? cache = null;
        IUIAutomationCondition? condition = null;
        IUIAutomationElementArray? elements = null;
        try
        {
            uia = new CUIAutomation();
            root = uia.ElementFromHandle(foreground);
            if (root == null)
            {
                return;
            }

            cache = uia.CreateCacheRequest();
            cache.AddProperty(UIA_PropertyIds.UIA_ControlTypePropertyId);
            cache.AddProperty(UIA_PropertyIds.UIA_BoundingRectanglePropertyId);
            cache.AddProperty(UIA_PropertyIds.UIA_IsEnabledPropertyId);
            cache.AddProperty(UIA_PropertyIds.UIA_IsOffscreenPropertyId);
            cache.AutomationElementMode = AutomationElementMode.AutomationElementMode_None;

            foreach (var controlTypeId in new[] { UIA_ControlTypeIds.UIA_EditControlTypeId, UIA_ControlTypeIds.UIA_ComboBoxControlTypeId })
            {
                condition = uia.CreatePropertyCondition(UIA_PropertyIds.UIA_ControlTypePropertyId, controlTypeId);
                elements = root.FindAllBuildCache(TreeScope.TreeScope_Descendants, condition, cache);
                if (elements == null)
                {
                    continue;
                }

                var bestScore = int.MaxValue;
                var clickX = 0;
                var clickY = 0;
                var count = elements.Length;
                for (var i = 0; i < count; i++)
                {
                    IUIAutomationElement? element = null;
                    try
                    {
                        element = elements.GetElement(i);
                        if (element == null || element.CachedIsEnabled == 0 || element.CachedIsOffscreen != 0)
                        {
                            continue;
                        }

                        var rect = element.CachedBoundingRectangle;
                        var bounds = new PixelRect(rect.left, rect.top, rect.right - rect.left, rect.bottom - rect.top);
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
                elements = null;
                ComRelease.Release(condition);
                condition = null;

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
            ComRelease.Release(uia);
        }
    }

    private static void Execute(HintTarget target, bool isForeground, bool rightClick)
    {
        try
        {
            if (target.ControlTypeName == "DesktopIcon")
            {
                if (rightClick)
                {
                    NativeMethods.RightClick(target.ClickX, target.ClickY);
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

    private static bool TryPatternAction(int x, int y)
    {
        IUIAutomation? uia = null;
        IUIAutomationElement? element = null;
        try
        {
            uia = new CUIAutomation();
            element = uia.ElementFromPoint(new tagPOINT { x = x, y = y });
            if (element == null || element.CurrentIsEnabled == 0)
            {
                return false;
            }

            var pattern = element.GetCurrentPattern(UIA_PatternIds.UIA_InvokePatternId);
            if (pattern is IUIAutomationInvokePattern invoke)
            {
                invoke.Invoke();
                return true;
            }

            pattern = element.GetCurrentPattern(UIA_PatternIds.UIA_TogglePatternId);
            if (pattern is IUIAutomationTogglePattern toggle)
            {
                toggle.Toggle();
                return true;
            }

            pattern = element.GetCurrentPattern(UIA_PatternIds.UIA_SelectionItemPatternId);
            if (pattern is IUIAutomationSelectionItemPattern selection)
            {
                selection.Select();
                return true;
            }

            pattern = element.GetCurrentPattern(UIA_PatternIds.UIA_ExpandCollapsePatternId);
            if (pattern is IUIAutomationExpandCollapsePattern expandCollapse)
            {
                var state = expandCollapse.CurrentExpandCollapseState;
                if (state == ExpandCollapseState.ExpandCollapseState_Collapsed)
                {
                    expandCollapse.Expand();
                    return true;
                }

                if (state == ExpandCollapseState.ExpandCollapseState_Expanded)
                {
                    expandCollapse.Collapse();
                    return true;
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
            ComRelease.Release(uia);
        }
    }
}
