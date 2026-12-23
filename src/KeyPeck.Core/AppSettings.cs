using System.Text.Json.Serialization;

namespace KeyPeck.Core;

[JsonConverter(typeof(JsonStringEnumConverter<UserProfile>))]
public enum UserProfile
{
    Safe,
    Full,
}

[JsonConverter(typeof(JsonStringEnumConverter<AppMode>))]
public enum AppMode
{
    Full,
    HintsOnly,
    Skip,
}

public enum GlobalAction
{
    ScrollDown,
    ScrollUp,
    ScrollCenteredDown,
    ScrollCenteredUp,
    FocusInput,
    GoBack,
    GoForward,
    Pause,
}

public sealed class TriggerBinding
{
    public string Chord { get; set; } = string.Empty;

    public bool Guarded { get; set; }
}

public sealed class AppSettings
{
    private const double MinBadgeScale = 0.8;
    private const double MaxBadgeScale = 2.0;

    private static readonly HashSet<string> BrowserProcesses = new(StringComparer.OrdinalIgnoreCase)
    {
        "chrome",
        "msedge",
        "firefox",
        "brave",
        "opera",
        "vivaldi",
        "chromium",
        "arc",
        "zen",
        "floorp",
        "librewolf",
        "waterfox",
        "thorium",
    };

    private List<string> _extraSkippedProcesses = new();
    private List<TriggerBinding> _customTriggers = new();
    private Dictionary<string, AppMode> _perAppModes = new(StringComparer.OrdinalIgnoreCase);

    public UserProfile Profile { get; set; } = UserProfile.Full;

    public bool UseShiftF { get; set; } = true;

    public bool UseAltSemicolon { get; set; } = true;

    public bool SkipBrowsers { get; set; } = true;

    public List<string> ExtraSkippedProcesses
    {
        get => _extraSkippedProcesses;
        set => _extraSkippedProcesses = value ?? new List<string>();
    }

    public bool EnableScrollKeys { get; set; } = true;

    public bool EnableCenterScrollKeys { get; set; } = true;

    public bool EnableNavigationKeys { get; set; } = true;

    public bool EnableFocusInput { get; set; } = true;

    public List<TriggerBinding> CustomTriggers
    {
        get => _customTriggers;
        set => _customTriggers = NormalizeCustomTriggers(value);
    }

    public Dictionary<string, AppMode> PerAppModes
    {
        get => _perAppModes;
        set => _perAppModes = NormalizePerAppModes(value);
    }

    public bool SubgridInNudge { get; set; } = true;

    public double BadgeScale { get; set; } = 1.0;

    public bool AutoPauseForScreenReader { get; set; } = true;

    public bool OnlyForeground { get; set; } = false;

    public bool DebugLog { get; set; } = false;

    [JsonIgnore]
    public bool HasEnabledTrigger => UseShiftF || UseAltSemicolon || HasValidCustomTrigger();

    public bool IsGlobalActionEnabled(GlobalAction action) => action switch
    {
        GlobalAction.Pause => true,
        GlobalAction.ScrollDown or GlobalAction.ScrollUp => Profile == UserProfile.Full && EnableScrollKeys,
        GlobalAction.ScrollCenteredDown or GlobalAction.ScrollCenteredUp => Profile == UserProfile.Full && EnableCenterScrollKeys,
        GlobalAction.FocusInput => Profile == UserProfile.Full && EnableFocusInput,
        GlobalAction.GoBack or GlobalAction.GoForward => Profile == UserProfile.Full && EnableNavigationKeys,
        _ => false,
    };

    public AppMode? GetExplicitAppMode(string? processName)
    {
        var normalized = NormalizeProcessName(processName);
        if (normalized.Length == 0)
        {
            return null;
        }

        if (_perAppModes.TryGetValue(normalized, out var explicitMode))
        {
            return explicitMode;
        }

        foreach (var pair in _perAppModes)
        {
            if (string.Equals(NormalizeProcessName(pair.Key), normalized, StringComparison.OrdinalIgnoreCase))
            {
                return pair.Value;
            }
        }

        if (ShouldSkipByList(_extraSkippedProcesses, normalized)
            || (SkipBrowsers && BrowserProcesses.Contains(normalized)))
        {
            return AppMode.Skip;
        }

        return null;
    }

    public bool ShouldSkipProcess(string? processName) =>
        GetExplicitAppMode(processName) == AppMode.Skip;

    public void SetAppMode(string? processName, AppMode mode)
    {
        var normalized = NormalizeProcessName(processName);
        if (normalized.Length == 0)
        {
            return;
        }

        _perAppModes[normalized] = mode;
    }

    public List<TriggerBinding> GetTriggerBindings()
    {
        var bindings = new List<TriggerBinding>();
        if (UseShiftF)
        {
            bindings.Add(new TriggerBinding { Chord = "Shift+F", Guarded = true });
        }

        if (UseAltSemicolon)
        {
            bindings.Add(new TriggerBinding { Chord = "Alt+;", Guarded = false });
        }

        bindings.AddRange(NormalizeCustomTriggers(_customTriggers));
        return bindings;
    }

    public AppSettings Clone() => new()
    {
        Profile = Profile,
        UseShiftF = UseShiftF,
        UseAltSemicolon = UseAltSemicolon,
        SkipBrowsers = SkipBrowsers,
        ExtraSkippedProcesses = new List<string>(_extraSkippedProcesses),
        EnableScrollKeys = EnableScrollKeys,
        EnableCenterScrollKeys = EnableCenterScrollKeys,
        EnableNavigationKeys = EnableNavigationKeys,
        EnableFocusInput = EnableFocusInput,
        CustomTriggers = _customTriggers,
        PerAppModes = _perAppModes,
        SubgridInNudge = SubgridInNudge,
        BadgeScale = BadgeScale,
        AutoPauseForScreenReader = AutoPauseForScreenReader,
        OnlyForeground = OnlyForeground,
        DebugLog = DebugLog,
    };

    public void Normalize()
    {
        ExtraSkippedProcesses = NormalizeProcesses(_extraSkippedProcesses);
        CustomTriggers = _customTriggers;
        PerAppModes = _perAppModes;
        BadgeScale = double.IsNaN(BadgeScale) || double.IsInfinity(BadgeScale)
            ? 1.0
            : Math.Clamp(BadgeScale, MinBadgeScale, MaxBadgeScale);
    }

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

    private static bool ShouldSkipByList(List<string> processes, string normalizedProcess)
    {
        for (var i = 0; i < processes.Count; i++)
        {
            if (string.Equals(NormalizeProcessName(processes[i]), normalizedProcess, StringComparison.OrdinalIgnoreCase))
            {
                return true;
            }
        }

        return false;
    }

    private bool HasValidCustomTrigger()
    {
        for (var i = 0; i < _customTriggers.Count; i++)
        {
            if (KeyChordParser.TryParse(_customTriggers[i]?.Chord, out _))
            {
                return true;
            }
        }

        return false;
    }

    private static List<TriggerBinding> NormalizeCustomTriggers(IEnumerable<TriggerBinding>? bindings)
    {
        var result = new List<TriggerBinding>();
        if (bindings is null)
        {
            return result;
        }

        var seen = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        foreach (var binding in bindings)
        {
            if (binding is null)
            {
                continue;
            }

            var chord = (binding.Chord ?? string.Empty).Trim();
            if (chord.Length == 0 || !seen.Add(chord))
            {
                continue;
            }

            result.Add(new TriggerBinding { Chord = chord, Guarded = binding.Guarded });
        }

        return result;
    }

    private static Dictionary<string, AppMode> NormalizePerAppModes(IEnumerable<KeyValuePair<string, AppMode>>? modes)
    {
        var result = new Dictionary<string, AppMode>(StringComparer.OrdinalIgnoreCase);
        if (modes is null)
        {
            return result;
        }

        foreach (var pair in modes)
        {
            var key = NormalizeProcessName(pair.Key);
            if (key.Length > 0)
            {
                result[key] = pair.Value;
            }
        }

        return result;
    }
}
