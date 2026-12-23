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

    // Foreground first, regular windows next, taskbars last.
    public static int WindowSortPriority(bool isForeground, string? windowClass) =>
        isForeground ? 0 : IsTaskbarWindowClass(windowClass) ? 2 : 1;
}
