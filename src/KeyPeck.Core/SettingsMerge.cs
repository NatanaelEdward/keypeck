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

    public static AppSettings ApplyWindowEdits(AppSettings latest, AppSettings baseline, AppSettings edited)
    {
        ArgumentNullException.ThrowIfNull(latest);
        ArgumentNullException.ThrowIfNull(baseline);
        ArgumentNullException.ThrowIfNull(edited);

        var merged = latest.Clone();
        merged.UseShiftF = edited.UseShiftF;
        merged.UseAltSemicolon = edited.UseAltSemicolon;
        merged.SkipBrowsers = edited.SkipBrowsers;
        merged.Profile = edited.Profile;
        merged.EnableScrollKeys = edited.EnableScrollKeys;
        merged.EnableCenterScrollKeys = edited.EnableCenterScrollKeys;
        merged.EnableNavigationKeys = edited.EnableNavigationKeys;
        merged.EnableFocusInput = edited.EnableFocusInput;
        merged.SubgridInNudge = edited.SubgridInNudge;
        merged.BadgeScale = edited.BadgeScale;
        merged.AutoPauseForScreenReader = edited.AutoPauseForScreenReader;
        merged.OnlyForeground = edited.OnlyForeground;
        merged.DebugLog = edited.DebugLog;
        merged.ExtraSkippedProcesses = new List<string>(edited.ExtraSkippedProcesses);
        merged.PerAppModes = MergePerAppModes(latest.PerAppModes, baseline.PerAppModes, edited.PerAppModes);
        merged.Normalize();
        return merged;
    }

    private static Dictionary<string, AppMode> MergePerAppModes(
        Dictionary<string, AppMode> latest,
        Dictionary<string, AppMode> baseline,
        Dictionary<string, AppMode> edited)
    {
        var latestMap = NormalizeModes(latest);
        var baselineMap = NormalizeModes(baseline);
        var editedMap = NormalizeModes(edited);
        var keys = new HashSet<string>(latestMap.Keys, StringComparer.OrdinalIgnoreCase);
        keys.UnionWith(baselineMap.Keys);
        keys.UnionWith(editedMap.Keys);

        var merged = new Dictionary<string, AppMode>(StringComparer.OrdinalIgnoreCase);
        foreach (var key in keys)
        {
            AppMode? baselineEntry = baselineMap.TryGetValue(key, out var baselineMode) ? baselineMode : null;
            AppMode? editedEntry = editedMap.TryGetValue(key, out var editedMode) ? editedMode : null;
            if (editedEntry != baselineEntry)
            {
                if (editedEntry is { } mode)
                {
                    merged[key] = mode;
                }
            }
            else if (latestMap.TryGetValue(key, out var latestMode))
            {
                merged[key] = latestMode;
            }
        }

        return merged;
    }

    private static Dictionary<string, AppMode> NormalizeModes(Dictionary<string, AppMode> modes)
    {
        var result = new Dictionary<string, AppMode>(StringComparer.OrdinalIgnoreCase);
        foreach (var pair in modes)
        {
            var key = AppSettings.NormalizeProcessName(pair.Key);
            if (key.Length > 0)
            {
                result[key] = pair.Value;
            }
        }

        return result;
    }
}
