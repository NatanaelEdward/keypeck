namespace KeyPeck.Core;

public static class TargetPolicy
{
    private const int EditControlTypeId = 50004;

    public static bool IsExplorerPropertyCell(string? windowClass, int controlTypeId, string? className) =>
        windowClass is "CabinetWClass" or "ExploreWClass"
        && controlTypeId == EditControlTypeId
        && string.Equals(className, "UIProperty", StringComparison.Ordinal);

    public static bool IsTaskbarWindowClass(string? windowClass) =>
        windowClass is "Shell_TrayWnd" or "Shell_SecondaryTrayWnd";

    public static bool IsDesktopShellClass(string? className)
    {
        var trimmed = className?.Trim();
        return string.Equals(trimmed, "Progman", StringComparison.OrdinalIgnoreCase)
            || string.Equals(trimmed, "WorkerW", StringComparison.OrdinalIgnoreCase);
    }

    public static bool IsInForegroundOnlyScope(bool isForeground, bool onlyForeground) =>
        !onlyForeground || isForeground;

    // Foreground first, regular windows next, taskbars last.
    public static int WindowSortPriority(bool isForeground, string? windowClass) =>
        isForeground ? 0 : IsTaskbarWindowClass(windowClass) ? 2 : 1;

    public static bool CanDispatchClick(
        bool cancellationRequested,
        bool expired,
        bool actionCurrent,
        bool modifiersDown,
        bool foregroundMatches,
        bool pointInBounds,
        bool expectedRootPresent,
        bool rootMatches) =>
        !cancellationRequested
        && !expired
        && actionCurrent
        && !modifiersDown
        && foregroundMatches
        && pointInBounds
        && expectedRootPresent
        && rootMatches;
}
