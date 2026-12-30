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

    [Fact]
    public void DelayedClick_ChangedRoot_Aborts()
    {
        Assert.False(TargetPolicy.CanDispatchClick(
            cancellationRequested: false,
            expired: false,
            actionCurrent: true,
            modifiersDown: false,
            foregroundMatches: true,
            pointInBounds: true,
            expectedRootPresent: true,
            rootMatches: false));
    }

    [Fact]
    public void DelayedClick_UnchangedBackgroundRoot_Allows()
    {
        // The intended target root may be a visible background window; only the
        // original foreground and the root under the point must stay unchanged.
        Assert.True(TargetPolicy.CanDispatchClick(
            cancellationRequested: false,
            expired: false,
            actionCurrent: true,
            modifiersDown: false,
            foregroundMatches: true,
            pointInBounds: true,
            expectedRootPresent: true,
            rootMatches: true));
    }

    [Theory]
    [InlineData(true, false, true, false, true, true, true, true)]
    [InlineData(false, true, true, false, true, true, true, true)]
    [InlineData(false, false, false, false, true, true, true, true)]
    [InlineData(false, false, true, true, true, true, true, true)]
    [InlineData(false, false, true, false, false, true, true, true)]
    [InlineData(false, false, true, false, true, false, true, true)]
    [InlineData(false, false, true, false, true, true, false, true)]
    [InlineData(false, false, true, false, true, true, true, false)]
    public void DelayedClick_AnyFinalCheckFailure_Aborts(
        bool cancelled,
        bool expired,
        bool actionCurrent,
        bool modifiersDown,
        bool foregroundMatches,
        bool pointInBounds,
        bool expectedRootPresent,
        bool rootMatches)
    {
        Assert.False(TargetPolicy.CanDispatchClick(
            cancelled,
            expired,
            actionCurrent,
            modifiersDown,
            foregroundMatches,
            pointInBounds,
            expectedRootPresent,
            rootMatches));
    }
}
