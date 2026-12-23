namespace KeyPeck.Core;

public static class SettingsMerge
{
    // Applies only the fields the Settings window edits onto the latest snapshot so
    // concurrent tray changes (PerAppModes, SkipBrowsers) are not overwritten by a stale window clone.
    public static AppSettings ApplyUiFields(AppSettings latest, AppSettings ui)
    {
        ArgumentNullException.ThrowIfNull(latest);
        ArgumentNullException.ThrowIfNull(ui);
        var merged = latest.Clone();
        merged.UseShiftF = ui.UseShiftF;
        merged.UseAltSemicolon = ui.UseAltSemicolon;
        merged.SkipBrowsers = ui.SkipBrowsers;
        merged.ExtraSkippedProcesses = AppSettings.NormalizeProcesses(ui.ExtraSkippedProcesses);
        merged.Normalize();
        return merged;
    }
}
