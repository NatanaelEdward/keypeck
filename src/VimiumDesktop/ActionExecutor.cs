using Interop.UIAutomationClient;
using VimiumDesktop.Native;

namespace VimiumDesktop;

internal sealed class ActionExecutor
{
    public Task ExecuteAsync(HintTarget target, bool isForeground, bool rightClick = false) =>
        Task.Factory.StartNew(
            () => Execute(target, isForeground, rightClick),
            CancellationToken.None,
            TaskCreationOptions.LongRunning,
            TaskScheduler.Default);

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
