using System.Windows.Automation;
using VimiumDesktop.Native;

namespace VimiumDesktop;

internal sealed class ActionExecutor
{
    public Task ExecuteAsync(HintTarget target, bool isForeground) =>
        Task.Run(() => Execute(target, isForeground));

    private static void Execute(HintTarget target, bool isForeground)
    {
        if (target.ControlTypeName == "DesktopIcon")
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

        if (target.Element != null)
        {
            try
            {
                if (TryPatternAction(target.Element))
                {
                    return;
                }
            }
            catch
            {
                // Stale or unsupported pattern; fall back to a real click at the saved point.
            }
        }

        NativeMethods.LeftClick(target.ClickX, target.ClickY);
    }

    private static bool TryPatternAction(AutomationElement element)
    {
        if (!element.Current.IsEnabled)
        {
            return false;
        }

        object pattern;
        if (element.TryGetCurrentPattern(InvokePattern.Pattern, out pattern))
        {
            ((InvokePattern)pattern).Invoke();
            return true;
        }

        if (element.TryGetCurrentPattern(TogglePattern.Pattern, out pattern))
        {
            ((TogglePattern)pattern).Toggle();
            return true;
        }

        if (element.TryGetCurrentPattern(SelectionItemPattern.Pattern, out pattern))
        {
            ((SelectionItemPattern)pattern).Select();
            return true;
        }

        if (element.TryGetCurrentPattern(ExpandCollapsePattern.Pattern, out pattern))
        {
            var expandCollapse = (ExpandCollapsePattern)pattern;
            var state = expandCollapse.Current.ExpandCollapseState;
            if (state == ExpandCollapseState.Collapsed)
            {
                expandCollapse.Expand();
                return true;
            }

            if (state == ExpandCollapseState.Expanded)
            {
                expandCollapse.Collapse();
                return true;
            }
        }

        return false;
    }
}
