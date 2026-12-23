namespace KeyPeck.Core;

public readonly record struct OverlayPalette(int BadgeBack, int BadgeText, int BadgePrefix, int Border, int Dim, int GridLine);

public static class OverlayTheme
{
    public static OverlayPalette Default { get; } = new(
        unchecked((int)0xFFFFF785),
        unchecked((int)0xFF111111),
        unchecked((int)0xFF7A6000),
        unchecked((int)0xFFE3BE23),
        0x24000000,
        unchecked((int)0x80FFFFFF));

    public static OverlayPalette HighContrast(
        int window,
        int windowText,
        int btnFace,
        int btnText,
        int highlight,
        int highlightText) => new(
        highlight,
        highlightText,
        highlightText,
        windowText,
        0x40000000,
        windowText);

    public static int FromColorRef(int colorRef) =>
        unchecked((int)(0xFF000000u
            | ((uint)(colorRef & 0xFF) << 16)
            | (uint)(colorRef & 0xFF00)
            | ((uint)(colorRef >> 16) & 0xFF)));

    public static OverlayPalette HighContrastFromColorRefs(
        int window,
        int windowText,
        int btnFace,
        int btnText,
        int highlight,
        int highlightText) => HighContrast(
        FromColorRef(window),
        FromColorRef(windowText),
        FromColorRef(btnFace),
        FromColorRef(btnText),
        FromColorRef(highlight),
        FromColorRef(highlightText));
}

public static class OverlayMetrics
{
    public const double MinBadgeScale = 0.8;
    public const double MaxBadgeScale = 2.0;

    public static double NormalizeBadgeScale(double value) =>
        double.IsFinite(value) && value > 0
            ? Math.Clamp(value, MinBadgeScale, MaxBadgeScale)
            : 1.0;

    public static (int Width, int Height) HintBadgeSize(string label, double dpiX, double dpiY, double badgeScale) =>
        Size(label?.Length ?? 0, 9, 12, 19, dpiX, dpiY, badgeScale);

    public static (int Width, int Height) GridBadgeSize(string label, double dpiX, double dpiY, double badgeScale) =>
        Size(label?.Length ?? 0, 10, 16, 24, dpiX, dpiY, badgeScale);

    public static double FitFontSize(
        double preferredSize,
        double measuredWidth,
        double measuredHeight,
        double availableWidth,
        double availableHeight)
    {
        if (!double.IsFinite(preferredSize) || preferredSize <= 0
            || !double.IsFinite(availableWidth) || !double.IsFinite(availableHeight)
            || availableWidth <= 0 || availableHeight <= 0)
        {
            return 1.0;
        }

        var scale = 1.0;
        if (double.IsFinite(measuredWidth) && measuredWidth > 0 && measuredWidth > availableWidth)
        {
            scale = Math.Min(scale, availableWidth / measuredWidth);
        }

        if (double.IsFinite(measuredHeight) && measuredHeight > 0 && measuredHeight > availableHeight)
        {
            scale = Math.Min(scale, availableHeight / measuredHeight);
        }

        return Math.Max(1.0, preferredSize * scale);
    }

    internal static double ValidDpi(double dpi) =>
        double.IsFinite(dpi) && dpi > 0 ? dpi : 1.0;

    internal static int ToPixels(double value)
    {
        if (double.IsNaN(value) || value <= 1)
        {
            return 1;
        }

        return value >= int.MaxValue ? int.MaxValue : (int)Math.Ceiling(value);
    }

    private static (int Width, int Height) Size(
        int labelLength,
        int charWidth,
        int horizontalPadding,
        int baseHeight,
        double dpiX,
        double dpiY,
        double badgeScale)
    {
        var scale = NormalizeBadgeScale(badgeScale);
        var width = ((charWidth * labelLength) + horizontalPadding) * ValidDpi(dpiX) * scale;
        var height = baseHeight * ValidDpi(dpiY) * scale;
        return (ToPixels(width), ToPixels(height));
    }
}
