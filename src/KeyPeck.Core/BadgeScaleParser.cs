using System.Globalization;

namespace KeyPeck.Core;

public static class BadgeScaleParser
{
    public const double Min = 0.8;
    public const double Max = 2.0;

    public static bool TryParse(string? text, out double value)
    {
        value = 1.0;
        if (string.IsNullOrWhiteSpace(text))
        {
            return false;
        }

        var trimmed = text.Trim();
        if (!double.TryParse(trimmed, NumberStyles.Float, CultureInfo.InvariantCulture, out var parsed)
            && !double.TryParse(trimmed, NumberStyles.Float, CultureInfo.CurrentCulture, out parsed))
        {
            return false;
        }

        if (!double.IsFinite(parsed) || parsed < Min || parsed > Max)
        {
            return false;
        }

        value = parsed;
        return true;
    }
}
