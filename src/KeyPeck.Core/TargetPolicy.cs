namespace KeyPeck.Core;

public static class TargetPolicy
{
    private const int EditControlTypeId = 50004;

    public static bool IsExplorerPropertyCell(string? windowClass, int controlTypeId, string? className) =>
        windowClass is "CabinetWClass" or "ExploreWClass"
        && controlTypeId == EditControlTypeId
        && string.Equals(className, "UIProperty", StringComparison.Ordinal);
}
