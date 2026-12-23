namespace KeyPeck.Core;

public static class PerAppModeEditor
{
    public static List<KeyValuePair<string, AppMode>> BuildEntries(AppSettings settings)
    {
        ArgumentNullException.ThrowIfNull(settings);

        var modes = new Dictionary<string, AppMode>(StringComparer.OrdinalIgnoreCase);
        foreach (var pair in settings.PerAppModes)
        {
            var key = AppSettings.NormalizeProcessName(pair.Key);
            if (key.Length > 0)
            {
                modes[key] = pair.Value;
            }
        }

        foreach (var process in settings.ExtraSkippedProcesses)
        {
            var key = AppSettings.NormalizeProcessName(process);
            if (key.Length > 0 && !modes.ContainsKey(key))
            {
                modes[key] = AppMode.Skip;
            }
        }

        return modes
            .OrderBy(pair => pair.Key, StringComparer.Ordinal)
            .ToList();
    }

    public static AppSettings ApplyEntries(AppSettings settings, IEnumerable<KeyValuePair<string, AppMode>> entries)
    {
        ArgumentNullException.ThrowIfNull(settings);
        ArgumentNullException.ThrowIfNull(entries);

        var modes = new Dictionary<string, AppMode>(StringComparer.OrdinalIgnoreCase);
        foreach (var entry in entries)
        {
            var key = AppSettings.NormalizeProcessName(entry.Key);
            if (key.Length > 0)
            {
                modes[key] = entry.Value;
            }
        }

        var updated = settings.Clone();
        updated.PerAppModes = modes;
        updated.ExtraSkippedProcesses = new List<string>();
        updated.Normalize();
        return updated;
    }
}
