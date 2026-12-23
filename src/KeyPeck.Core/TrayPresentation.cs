namespace KeyPeck.Core;

public static class TrayPresentation
{
    public const string PausedTip = "KeyPeck - paused (Ctrl+Alt+F12)";
    private const string FallbackTip = "KeyPeck - Shift+F hints";

    public static string BuildTip(bool paused, string? triggerSummary)
    {
        if (paused)
        {
            return PausedTip;
        }

        var summary = (triggerSummary ?? string.Empty).Trim();
        return summary.Length == 0 ? FallbackTip : $"KeyPeck - {summary}";
    }
}
