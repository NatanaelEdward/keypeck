namespace KeyPeck.Core;

public static class SettingsLayout
{
    public const int LeftMargin = 16;
    public const int RightMargin = 12;
    public const int LeftColumnWidth = 286;
    public const int RightColumnWidth = 260;
    public const int ColumnGap = 16;
    public const int RightColumnX = LeftMargin + LeftColumnWidth + ColumnGap;
    public const int TwoColumnWidthLogical = RightColumnX + RightColumnWidth + RightMargin;
    public const int LeftPanelBottomLogical = 465;
    public const int RightPanelTopLogical = 8;
    public const int RightPanelBottomLogical = 355;
    public const int StackGapLogical = 16;
    public const int BottomMarginLogical = 16;
    public const int TwoColumnContentHeightLogical = 466;
    public const int StackShiftLogical = LeftPanelBottomLogical + StackGapLogical - RightPanelTopLogical;
    public const int StackedContentHeightLogical = RightPanelBottomLogical + StackShiftLogical + BottomMarginLogical;

    public static bool UseTwoColumns(int usableWidthPhysical, double scale)
    {
        if (usableWidthPhysical <= 0 || scale <= 0 || double.IsNaN(scale) || double.IsInfinity(scale))
        {
            return false;
        }

        var requiredPhysical = (int)Math.Ceiling(TwoColumnWidthLogical * scale);
        return usableWidthPhysical >= requiredPhysical;
    }

    public static int ContentHeightLogical(bool stacked) =>
        stacked ? StackedContentHeightLogical : TwoColumnContentHeightLogical;

    public static int MapX(int logicalX, bool stacked) =>
        !stacked || logicalX < RightColumnX
            ? logicalX
            : LeftMargin + (logicalX - RightColumnX);

    public static int MapY(int logicalY, bool stacked, bool rightColumn) =>
        stacked && rightColumn ? logicalY + StackShiftLogical : logicalY;
}
