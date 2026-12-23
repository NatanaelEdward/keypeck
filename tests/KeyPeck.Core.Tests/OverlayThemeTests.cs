using KeyPeck.Core;

namespace KeyPeck.Core.Tests;

public class OverlayThemeTests
{
    [Fact]
    public void Default_MatchesCurrentYellowTheme()
    {
        var palette = OverlayTheme.Default;

        Assert.Equal(unchecked((int)0xFFFFF785), palette.BadgeBack);
        Assert.Equal(unchecked((int)0xFF111111), palette.BadgeText);
        Assert.Equal(unchecked((int)0xFF7A6000), palette.BadgePrefix);
        Assert.Equal(unchecked((int)0xFFE3BE23), palette.Border);
        Assert.Equal(0x24000000, palette.Dim);
        Assert.Equal(unchecked((int)0x80FFFFFF), palette.GridLine);
    }

    [Fact]
    public void HighContrast_MapsOpaqueArgbColorsExactly()
    {
        var palette = OverlayTheme.HighContrast(
            window: unchecked((int)0xFF123456),
            windowText: unchecked((int)0xFF000000),
            btnFace: unchecked((int)0xFFF0F0F0),
            btnText: unchecked((int)0xFF111111),
            highlight: unchecked((int)0xFF0078D4),
            highlightText: unchecked((int)0xFFFFFFFF));

        Assert.Equal(unchecked((int)0xFF0078D4), palette.BadgeBack);
        Assert.Equal(unchecked((int)0xFFFFFFFF), palette.BadgeText);
        Assert.Equal(unchecked((int)0xFFFFFFFF), palette.BadgePrefix);
        Assert.Equal(unchecked((int)0xFF000000), palette.Border);
        Assert.Equal(0x40000000, palette.Dim);
        Assert.Equal(unchecked((int)0xFF000000), palette.GridLine);
        Assert.NotEqual(OverlayTheme.Default, palette);
    }

    [Theory]
    [InlineData(unchecked((int)0x00D47800), unchecked((int)0xFF0078D4))]
    [InlineData(0x00000000, unchecked((int)0xFF000000))]
    [InlineData(0x00FFFFFF, unchecked((int)0xFFFFFFFF))]
    [InlineData(0x00123456, unchecked((int)0xFF563412))]
    [InlineData(0x007F00FF, unchecked((int)0xFFFF007F))]
    public void FromColorRef_ConvertsBgrColorRefToOpaqueArgb(int colorRef, int expectedArgb)
    {
        Assert.Equal(expectedArgb, OverlayTheme.FromColorRef(colorRef));
    }

    [Fact]
    public void FromColorRef_IgnoresHighByteOfColorRef()
    {
        Assert.Equal(
            unchecked((int)0xFF0078D4),
            OverlayTheme.FromColorRef(unchecked((int)0xABD47800)));
    }

    [Fact]
    public void HighContrastFromColorRefs_EndToEndMapsBaselineSystemColors()
    {
        var palette = OverlayTheme.HighContrastFromColorRefs(
            window: 0x00FFFFFF,
            windowText: 0x00000000,
            btnFace: 0x00F0F0F0,
            btnText: 0x00000000,
            highlight: 0x00D47800,
            highlightText: 0x00FFFFFF);

        Assert.Equal(unchecked((int)0xFF0078D4), palette.BadgeBack);
        Assert.Equal(unchecked((int)0xFFFFFFFF), palette.BadgeText);
        Assert.Equal(unchecked((int)0xFFFFFFFF), palette.BadgePrefix);
        Assert.Equal(unchecked((int)0xFF000000), palette.Border);
        Assert.Equal(0x40000000, palette.Dim);
        Assert.Equal(unchecked((int)0xFF000000), palette.GridLine);
    }

    [Theory]
    [InlineData(1.0, 1.0)]
    [InlineData(1.25, 1.25)]
    [InlineData(0.8, 0.8)]
    [InlineData(2.0, 2.0)]
    [InlineData(0.5, 0.8)]
    [InlineData(3.0, 2.0)]
    [InlineData(0.0, 1.0)]
    [InlineData(-1.0, 1.0)]
    [InlineData(double.NaN, 1.0)]
    [InlineData(double.PositiveInfinity, 1.0)]
    [InlineData(double.NegativeInfinity, 1.0)]
    public void NormalizeBadgeScale_ClampsOrFallsBackToOne(double input, double expected)
    {
        Assert.Equal(expected, OverlayMetrics.NormalizeBadgeScale(input));
    }

    [Theory]
    [InlineData(1, 1.0, 1.0, 1.0, 21, 19)]
    [InlineData(2, 1.0, 1.0, 1.0, 30, 19)]
    [InlineData(2, 1.25, 1.25, 1.0, 38, 24)]
    [InlineData(2, 1.25, 1.25, 1.5, 57, 36)]
    [InlineData(3, 2.0, 2.0, 2.0, 156, 76)]
    [InlineData(1, 1.5, 1.2, 1.0, 32, 23)]
    public void HintBadgeSize_UsesFormulaWithDpiAndBadgeScaleCeil(
        int labelLength,
        double dpiX,
        double dpiY,
        double badgeScale,
        int expectedWidth,
        int expectedHeight)
    {
        var label = new string('a', labelLength);

        Assert.Equal(
            (expectedWidth, expectedHeight),
            OverlayMetrics.HintBadgeSize(label, dpiX, dpiY, badgeScale));
    }

    [Theory]
    [InlineData(1, 1.0, 1.0, 1.0, 26, 24)]
    [InlineData(2, 1.0, 1.0, 1.0, 36, 24)]
    [InlineData(2, 1.25, 1.25, 1.0, 45, 30)]
    [InlineData(2, 1.25, 1.25, 1.5, 68, 45)]
    [InlineData(1, 2.0, 2.0, 2.0, 104, 96)]
    [InlineData(1, 1.5, 1.2, 1.0, 39, 29)]
    public void GridBadgeSize_UsesFormulaWithDpiAndBadgeScaleCeil(
        int labelLength,
        double dpiX,
        double dpiY,
        double badgeScale,
        int expectedWidth,
        int expectedHeight)
    {
        var label = new string('a', labelLength);

        Assert.Equal(
            (expectedWidth, expectedHeight),
            OverlayMetrics.GridBadgeSize(label, dpiX, dpiY, badgeScale));
    }

    [Fact]
    public void Sizes_AreAtLeastOnePixel()
    {
        Assert.Equal((1, 1), OverlayMetrics.HintBadgeSize(string.Empty, 0.001, 0.001, 0.8));
        Assert.Equal((1, 1), OverlayMetrics.GridBadgeSize(string.Empty, 0.001, 0.001, 0.8));
    }

    [Fact]
    public void Sizes_NormalizeBadgeScale()
    {
        var expectedHint = OverlayMetrics.HintBadgeSize("ab", 1, 1, 1);
        var expectedGrid = OverlayMetrics.GridBadgeSize("ab", 1, 1, 1);

        Assert.Equal(expectedHint, OverlayMetrics.HintBadgeSize("ab", 1, 1, 0));
        Assert.Equal(expectedHint, OverlayMetrics.HintBadgeSize("ab", 1, 1, double.NaN));
        Assert.Equal(expectedGrid, OverlayMetrics.GridBadgeSize("ab", 1, 1, 0));
        Assert.Equal(expectedGrid, OverlayMetrics.GridBadgeSize("ab", 1, 1, double.PositiveInfinity));
        Assert.Equal(
            OverlayMetrics.HintBadgeSize("ab", 1, 1, 0.8),
            OverlayMetrics.HintBadgeSize("ab", 1, 1, 0.5));
        Assert.Equal(
            OverlayMetrics.GridBadgeSize("ab", 1, 1, 2),
            OverlayMetrics.GridBadgeSize("ab", 1, 1, 5));
    }

    [Fact]
    public void Sizes_SaturateInsteadOfOverflowing()
    {
        var huge = OverlayMetrics.HintBadgeSize("s", 1e300, 1e300, 2);
        var hugeGrid = OverlayMetrics.GridBadgeSize("s", 1e300, 1e300, 2);

        Assert.Equal((int.MaxValue, int.MaxValue), huge);
        Assert.Equal((int.MaxValue, int.MaxValue), hugeGrid);
    }

    [Fact]
    public void FitFontSize_KeepsPreferredSizeWhenTextFits()
    {
        Assert.Equal(16.0, OverlayMetrics.FitFontSize(16.0, measuredWidth: 10, measuredHeight: 12, availableWidth: 30, availableHeight: 20));
        Assert.Equal(16.0, OverlayMetrics.FitFontSize(16.0, measuredWidth: 30, measuredHeight: 20, availableWidth: 30, availableHeight: 20));
    }

    [Theory]
    [InlineData(16.0, 20.0, 12.0, 10.0, 20.0, 8.0)]
    [InlineData(16.0, 10.0, 24.0, 30.0, 12.0, 8.0)]
    [InlineData(16.0, 40.0, 30.0, 20.0, 20.0, 8.0)]
    [InlineData(24.0, 37.5, 43.2, 33.0, 30.0, 16.666666666666668)]
    public void FitFontSize_ShrinksByTightestDimension(
        double preferred,
        double measuredWidth,
        double measuredHeight,
        double availableWidth,
        double availableHeight,
        double expected)
    {
        Assert.Equal(
            expected,
            OverlayMetrics.FitFontSize(preferred, measuredWidth, measuredHeight, availableWidth, availableHeight),
            precision: 10);
    }

    [Fact]
    public void FitFontSize_NeverReturnsBelowOnePixel()
    {
        Assert.Equal(1.0, OverlayMetrics.FitFontSize(16.0, 100, 100, 1, 1));
    }

    [Theory]
    [InlineData(double.NaN, 10, 10, 10, 10)]
    [InlineData(double.PositiveInfinity, 10, 10, 10, 10)]
    [InlineData(0.0, 10, 10, 10, 10)]
    [InlineData(-2.0, 10, 10, 10, 10)]
    [InlineData(16.0, 10, 10, 0, 10)]
    [InlineData(16.0, 10, 10, 10, -1)]
    [InlineData(16.0, 10, 10, double.NaN, 10)]
    [InlineData(16.0, 10, 10, 10, double.PositiveInfinity)]
    public void FitFontSize_InvalidInputs_ReturnOnePixel(
        double preferred,
        double measuredWidth,
        double measuredHeight,
        double availableWidth,
        double availableHeight)
    {
        Assert.Equal(
            1.0,
            OverlayMetrics.FitFontSize(preferred, measuredWidth, measuredHeight, availableWidth, availableHeight));
    }

    [Fact]
    public void FitFontSize_UnusableMeasurements_DoNotConstrain()
    {
        Assert.Equal(16.0, OverlayMetrics.FitFontSize(16.0, 0, 0, 30, 20));
        Assert.Equal(16.0, OverlayMetrics.FitFontSize(16.0, double.NaN, double.NaN, 30, 20));
        Assert.Equal(16.0, OverlayMetrics.FitFontSize(16.0, -5, -5, 30, 20));
    }
}
