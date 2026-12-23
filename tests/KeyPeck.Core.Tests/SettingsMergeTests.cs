using KeyPeck.Core;

namespace KeyPeck.Core.Tests;

public class SettingsMergeTests
{
    private static AppSettings Latest() => new()
    {
        Profile = UserProfile.Safe,
        UseShiftF = true,
        UseAltSemicolon = false,
        SkipBrowsers = false,
        ExtraSkippedProcesses = new List<string> { "calc" },
        EnableScrollKeys = false,
        EnableCenterScrollKeys = false,
        EnableNavigationKeys = false,
        EnableFocusInput = false,
        CustomTriggers = new List<TriggerBinding>
        {
            new() { Chord = "Ctrl+Shift+Space", Guarded = true },
        },
        PerAppModes = new Dictionary<string, AppMode>
        {
            ["notepad"] = AppMode.Skip,
            ["chrome"] = AppMode.HintsOnly,
        },
        SubgridInNudge = false,
        BadgeScale = 1.5,
        AutoPauseForScreenReader = false,
        OnlyForeground = true,
        DebugLog = true,
    };

    private static AppSettings Ui(bool shiftF, bool altSemicolon, bool skipBrowsers, params string[] extra) => new()
    {
        UseShiftF = shiftF,
        UseAltSemicolon = altSemicolon,
        SkipBrowsers = skipBrowsers,
        ExtraSkippedProcesses = new List<string>(extra),
    };

    [Fact]
    public void ApplyUiFields_PreservesNonUiFieldsFromLatest()
    {
        var latest = Latest();
        var ui = Ui(shiftF: false, altSemicolon: true, skipBrowsers: true, " Notepad.EXE ", "notepad", "   ", "mspaint.exe");

        var merged = SettingsMerge.ApplyUiFields(latest, ui);

        Assert.Equal(UserProfile.Safe, merged.Profile);
        Assert.False(merged.UseShiftF);
        Assert.True(merged.UseAltSemicolon);
        Assert.True(merged.SkipBrowsers);
        Assert.Equal(new[] { "notepad", "mspaint" }, merged.ExtraSkippedProcesses);

        Assert.False(merged.EnableScrollKeys);
        Assert.False(merged.EnableCenterScrollKeys);
        Assert.False(merged.EnableNavigationKeys);
        Assert.False(merged.EnableFocusInput);
        Assert.Equal(new[] { "Ctrl+Shift+Space" }, merged.CustomTriggers.Select(t => t.Chord));
        Assert.True(merged.CustomTriggers[0].Guarded);
        Assert.Equal(AppMode.Skip, merged.PerAppModes["notepad"]);
        Assert.Equal(AppMode.HintsOnly, merged.PerAppModes["chrome"]);
        Assert.False(merged.SubgridInNudge);
        Assert.Equal(1.5, merged.BadgeScale);
        Assert.False(merged.AutoPauseForScreenReader);
        Assert.True(merged.OnlyForeground);
        Assert.True(merged.DebugLog);

        // Inputs are not mutated.
        Assert.True(latest.UseShiftF);
        Assert.Equal(new[] { "calc" }, latest.ExtraSkippedProcesses);
        Assert.Equal(AppMode.Skip, latest.PerAppModes["notepad"]);
        Assert.True(ui.UseShiftF is false);
        Assert.Equal(new[] { " Notepad.EXE ", "notepad", "   ", "mspaint.exe" }, ui.ExtraSkippedProcesses);
    }

    [Fact]
    public void ApplyUiFields_TriggerPresenceReflectsValidCustomTriggers()
    {
        var withValidCustom = Latest();
        withValidCustom.CustomTriggers = new List<TriggerBinding> { new() { Chord = "Alt+J" } };
        var merged = SettingsMerge.ApplyUiFields(withValidCustom, Ui(false, false, true));
        Assert.True(merged.HasEnabledTrigger);

        var withMalformedCustom = Latest();
        withMalformedCustom.CustomTriggers = new List<TriggerBinding> { new() { Chord = "Alt+Qq" } };
        var invalid = SettingsMerge.ApplyUiFields(withMalformedCustom, Ui(false, false, true));
        Assert.False(invalid.HasEnabledTrigger);

        var builtInOn = SettingsMerge.ApplyUiFields(withMalformedCustom, Ui(true, false, true));
        Assert.True(builtInOn.HasEnabledTrigger);
    }

    [Fact]
    public void ApplyWindowEdits_CopiesUiOwnedFieldsAndPreservesLatestCustomTriggers()
    {
        var latest = Latest();
        var baseline = Latest();
        var edited = new AppSettings
        {
            Profile = UserProfile.Full,
            UseShiftF = false,
            UseAltSemicolon = true,
            SkipBrowsers = true,
            ExtraSkippedProcesses = new List<string> { " Notepad.EXE ", "notepad", "   ", "mspaint.exe" },
            EnableScrollKeys = true,
            EnableCenterScrollKeys = true,
            EnableNavigationKeys = true,
            EnableFocusInput = true,
            CustomTriggers = new List<TriggerBinding> { new() { Chord = "Alt+K" } },
            PerAppModes = new Dictionary<string, AppMode>
            {
                ["notepad"] = AppMode.Skip,
                ["chrome"] = AppMode.HintsOnly,
            },
            SubgridInNudge = true,
            BadgeScale = 1.75,
            AutoPauseForScreenReader = true,
            OnlyForeground = false,
            DebugLog = false,
        };

        var merged = SettingsMerge.ApplyWindowEdits(latest, baseline, edited);

        Assert.Equal(UserProfile.Full, merged.Profile);
        Assert.False(merged.UseShiftF);
        Assert.True(merged.UseAltSemicolon);
        Assert.True(merged.SkipBrowsers);
        Assert.Equal(new[] { "notepad", "mspaint" }, merged.ExtraSkippedProcesses);
        Assert.True(merged.EnableScrollKeys);
        Assert.True(merged.EnableCenterScrollKeys);
        Assert.True(merged.EnableNavigationKeys);
        Assert.True(merged.EnableFocusInput);
        Assert.True(merged.SubgridInNudge);
        Assert.Equal(1.75, merged.BadgeScale);
        Assert.True(merged.AutoPauseForScreenReader);
        Assert.False(merged.OnlyForeground);
        Assert.False(merged.DebugLog);
        Assert.Equal(new[] { "Ctrl+Shift+Space" }, merged.CustomTriggers.Select(t => t.Chord));
        Assert.True(merged.CustomTriggers[0].Guarded);

        // Inputs are not mutated.
        Assert.Equal(UserProfile.Safe, latest.Profile);
        Assert.Equal(new[] { "calc" }, latest.ExtraSkippedProcesses);
        Assert.Equal(1.5, latest.BadgeScale);
        Assert.Equal(new[] { "Alt+K" }, edited.CustomTriggers.Select(t => t.Chord));
        Assert.Equal(new[] { " Notepad.EXE ", "notepad", "   ", "mspaint.exe" }, edited.ExtraSkippedProcesses);
    }

    [Fact]
    public void ApplyWindowEdits_PerAppModes_ThreeWayMergeKeepsConcurrentTrayEditsAndAppliesUiEdits()
    {
        var baseline = new AppSettings
        {
            PerAppModes = new Dictionary<string, AppMode>
            {
                ["notepad"] = AppMode.Skip,
                ["chrome"] = AppMode.HintsOnly,
                ["calc"] = AppMode.Full,
            },
        };
        var edited = new AppSettings
        {
            PerAppModes = new Dictionary<string, AppMode>
            {
                ["notepad"] = AppMode.Full,
                ["chrome"] = AppMode.HintsOnly,
                [" NewApp.EXE "] = AppMode.HintsOnly,
            },
        };
        var latest = new AppSettings
        {
            PerAppModes = new Dictionary<string, AppMode>
            {
                ["notepad"] = AppMode.HintsOnly,
                ["chrome"] = AppMode.Skip,
                ["calc"] = AppMode.Full,
                ["trayapp"] = AppMode.Skip,
                ["oldkey"] = AppMode.Full,
            },
        };

        var merged = SettingsMerge.ApplyWindowEdits(latest, baseline, edited);

        Assert.Equal(AppMode.Full, merged.PerAppModes["notepad"]);
        Assert.Equal(AppMode.Skip, merged.PerAppModes["chrome"]);
        Assert.False(merged.PerAppModes.ContainsKey("calc"));
        Assert.Equal(AppMode.HintsOnly, merged.PerAppModes["newapp"]);
        Assert.Equal(AppMode.Skip, merged.PerAppModes["trayapp"]);
        Assert.Equal(AppMode.Full, merged.PerAppModes["oldkey"]);
        Assert.Equal(5, merged.PerAppModes.Count);

        // Inputs are not mutated.
        Assert.Equal(AppMode.HintsOnly, latest.PerAppModes["notepad"]);
        Assert.Equal(5, latest.PerAppModes.Count);
        Assert.False(edited.PerAppModes.ContainsKey("calc"));
    }

    [Fact]
    public void ApplyWindowEdits_NormalizesPerAppKeysAndDropsEmptyKeys()
    {
        var baseline = new AppSettings();
        baseline.PerAppModes["Foo.EXE"] = AppMode.Skip;
        var edited = new AppSettings();
        edited.PerAppModes[" foo "] = AppMode.Full;
        edited.PerAppModes["   "] = AppMode.Skip;
        edited.PerAppModes[".exe"] = AppMode.Full;
        var latest = new AppSettings();
        latest.PerAppModes["BAR.EXE"] = AppMode.HintsOnly;

        var merged = SettingsMerge.ApplyWindowEdits(latest, baseline, edited);

        Assert.Equal(AppMode.Full, merged.PerAppModes["foo"]);
        Assert.Equal(AppMode.HintsOnly, merged.PerAppModes["bar"]);
        Assert.Equal(2, merged.PerAppModes.Count);
    }

    [Theory]
    [InlineData(99.0, 2.0)]
    [InlineData(0.1, 0.8)]
    [InlineData(double.NaN, 1.0)]
    [InlineData(double.PositiveInfinity, 1.0)]
    public void ApplyWindowEdits_NormalizeClampsBadgeScale(double editedScale, double expected)
    {
        var latest = Latest();
        var baseline = Latest();
        var edited = Latest();
        edited.BadgeScale = editedScale;

        var merged = SettingsMerge.ApplyWindowEdits(latest, baseline, edited);

        Assert.Equal(expected, merged.BadgeScale);
    }

    [Fact]
    public void ApplyWindowEdits_RejectsNullArguments()
    {
        var settings = new AppSettings();

        Assert.Throws<ArgumentNullException>(() => SettingsMerge.ApplyWindowEdits(null!, settings, settings));
        Assert.Throws<ArgumentNullException>(() => SettingsMerge.ApplyWindowEdits(settings, null!, settings));
        Assert.Throws<ArgumentNullException>(() => SettingsMerge.ApplyWindowEdits(settings, settings, null!));
    }
}
