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
}
