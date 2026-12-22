using System.Windows.Automation;
using VimiumDesktop.Core;

namespace VimiumDesktop;

internal sealed record HintTarget(
    AutomationElement? Element,
    IntPtr WindowHandle,
    PixelRect Bounds,
    int ClickX,
    int ClickY,
    IntPtr MonitorHandle,
    bool IsForeground,
    string ControlTypeName,
    string Name);
