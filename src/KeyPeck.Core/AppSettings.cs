namespace KeyPeck.Core;

public sealed class AppSettings
{
    private static readonly HashSet<string> BrowserProcesses = new(StringComparer.OrdinalIgnoreCase)
    {
        "chrome",
        "msedge",
        "firefox",
        "brave",
        "opera",
        "vivaldi",
    };

    private List<string> _extraSkippedProcesses = new();
    private HashSet<string>? _normalizedExtraProcesses;

    public bool UseShiftF { get; set; } = true;

    public bool UseAltSemicolon { get; set; } = true;

    public bool SkipBrowsers { get; set; } = true;

    public List<string> ExtraSkippedProcesses
    {
        get => _extraSkippedProcesses;
        set
        {
            _extraSkippedProcesses = value ?? new List<string>();
            _normalizedExtraProcesses = null;
        }
    }

    public bool HasEnabledTrigger => UseShiftF || UseAltSemicolon;

    public bool ShouldSkipProcess(string? processName)
    {
        var normalized = NormalizeProcessName(processName);
        if (normalized.Length == 0)
        {
            return false;
        }

        if (SkipBrowsers && BrowserProcesses.Contains(normalized))
        {
            return true;
        }

        return NormalizedExtraProcesses.Contains(normalized);
    }

    private HashSet<string> NormalizedExtraProcesses =>
        _normalizedExtraProcesses ??= new HashSet<string>(
            NormalizeProcesses(_extraSkippedProcesses),
            StringComparer.OrdinalIgnoreCase);

    public static string NormalizeProcessName(string? processName)
    {
        var name = (processName ?? string.Empty).Trim().ToLowerInvariant();
        if (name.EndsWith(".exe", StringComparison.Ordinal))
        {
            name = name[..^4];
        }

        return name.Trim();
    }

    public static List<string> NormalizeProcesses(IEnumerable<string>? processes)
    {
        var result = new List<string>();
        if (processes is null)
        {
            return result;
        }

        var seen = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        foreach (var process in processes)
        {
            var normalized = NormalizeProcessName(process);
            if (normalized.Length > 0 && seen.Add(normalized))
            {
                result.Add(normalized);
            }
        }

        return result;
    }
}
