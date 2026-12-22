using VimiumDesktop.Core;

namespace VimiumDesktop;

internal sealed record HintTarget(
    IntPtr WindowHandle,
    PixelRect Bounds,
    int ClickX,
    int ClickY,
    IntPtr MonitorHandle,
    bool IsForeground,
    string ControlTypeName);
