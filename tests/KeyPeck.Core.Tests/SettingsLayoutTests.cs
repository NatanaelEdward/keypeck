using KeyPeck.Core;

namespace KeyPeck.Core.Tests;

public class SettingsLayoutTests
{
    [Theory]
    [InlineData(96)]
    [InlineData(120)]
    [InlineData(144)]
    [InlineData(168)]
    [InlineData(192)]
    public void TwoColumnThreshold_EqualAllowsAndOnePixelBelowStacks(int dpi)
    {
        var scale = dpi / 96.0;
        var threshold = (int)Math.Ceiling(SettingsLayout.TwoColumnWidthLogical * scale);

        Assert.False(SettingsLayout.UseTwoColumns(threshold - 1, scale));
        Assert.True(SettingsLayout.UseTwoColumns(threshold, scale));
        Assert.True(SettingsLayout.UseTwoColumns(threshold + 1, scale));
    }

    [Theory]
    [InlineData(96, 1024, true)]
    [InlineData(120, 1024, true)]
    [InlineData(144, 1024, true)]
    [InlineData(168, 1024, false)]
    [InlineData(192, 1024, false)]
    public void ConstrainedWorkArea_SelectsResponsiveModeAtEachDpi(int dpi, int usablePhysicalWidth, bool expectedTwoColumns)
    {
        var scale = dpi / 96.0;
        Assert.Equal(expectedTwoColumns, SettingsLayout.UseTwoColumns(usablePhysicalWidth, scale));
    }

    [Fact]
    public void StackedHeightAndControlMapping_FitWithinUsableWidth()
    {
        Assert.Equal(466, SettingsLayout.ContentHeightLogical(stacked: false));
        Assert.Equal(
            SettingsLayout.RightPanelBottomLogical + SettingsLayout.StackShiftLogical + SettingsLayout.BottomMarginLogical,
            SettingsLayout.ContentHeightLogical(stacked: true));
        Assert.True(SettingsLayout.ContentHeightLogical(stacked: true) > SettingsLayout.ContentHeightLogical(stacked: false));

        // Left and right column controls keep their widths; right-column controls move to the left margin.
        var leftRightEdge = SettingsLayout.MapX(16, stacked: true) + SettingsLayout.LeftColumnWidth;
        var modeX = SettingsLayout.RightColumnX + 158;
        var rightRightEdge = SettingsLayout.MapX(modeX, stacked: true) + 102;
        Assert.Equal(16 + 158 + 102, rightRightEdge);
        Assert.True(leftRightEdge <= SettingsLayout.TwoColumnWidthLogical - SettingsLayout.RightMargin);
        Assert.True(rightRightEdge <= SettingsLayout.LeftMargin + SettingsLayout.RightColumnWidth);
        Assert.True(SettingsLayout.RightColumnX + SettingsLayout.RightColumnWidth + SettingsLayout.RightMargin
            == SettingsLayout.TwoColumnWidthLogical);
        Assert.Equal(8 + SettingsLayout.StackShiftLogical, SettingsLayout.MapY(8, stacked: true, rightColumn: true));
        Assert.Equal(8, SettingsLayout.MapY(8, stacked: true, rightColumn: false));
    }
}
