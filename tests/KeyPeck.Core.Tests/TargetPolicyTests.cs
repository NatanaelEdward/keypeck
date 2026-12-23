using KeyPeck.Core;

namespace KeyPeck.Core.Tests;

public class TargetPolicyTests
{
    [Theory]
    [InlineData("CabinetWClass", 50004, "UIProperty", true)]
    [InlineData("ExploreWClass", 50004, "UIProperty", true)]
    [InlineData("CabinetWClass", 50004, "Edit", false)]
    [InlineData("CabinetWClass", 50029, "UIProperty", false)]
    [InlineData("Notepad", 50004, "UIProperty", false)]
    [InlineData(null, 50004, "UIProperty", false)]
    [InlineData("CabinetWClass", 50004, null, false)]
    [InlineData("CabinetWClass", 50004, "uiproperty", false)]
    public void IsExplorerPropertyCell_MatchesOnlyExplorerUiPropertyCells(
        string? windowClass,
        int controlTypeId,
        string? className,
        bool expected)
    {
        Assert.Equal(expected, TargetPolicy.IsExplorerPropertyCell(windowClass, controlTypeId, className));
    }

    [Theory]
    [InlineData("Shell_TrayWnd", true)]
    [InlineData("Shell_SecondaryTrayWnd", true)]
    [InlineData("CabinetWClass", false)]
    [InlineData("", false)]
    [InlineData(null, false)]
    public void IsTaskbarWindowClass_MatchesMainAndSecondaryTaskbars(string? windowClass, bool expected)
    {
        Assert.Equal(expected, TargetPolicy.IsTaskbarWindowClass(windowClass));
    }

    [Theory]
    [InlineData(true, "Shell_TrayWnd", 0)]
    [InlineData(true, "Notepad", 0)]
    [InlineData(false, "Shell_TrayWnd", 2)]
    [InlineData(false, "Shell_SecondaryTrayWnd", 2)]
    [InlineData(false, "Notepad", 1)]
    [InlineData(false, null, 1)]
    public void WindowSortPriority_ForegroundFirstThenTaskbarsLast(bool isForeground, string? windowClass, int expected)
    {
        Assert.Equal(expected, TargetPolicy.WindowSortPriority(isForeground, windowClass));
    }
}
