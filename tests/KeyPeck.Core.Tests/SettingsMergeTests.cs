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
}
