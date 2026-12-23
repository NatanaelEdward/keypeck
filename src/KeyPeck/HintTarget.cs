using KeyPeck.Core;

namespace KeyPeck;

internal sealed record HintTarget(
    IntPtr WindowHandle,
    PixelRect Bounds,
    int ClickX,
    int ClickY,
    IntPtr MonitorHandle,
    bool IsForeground,
    string ControlTypeName,
    string? Name = null);
