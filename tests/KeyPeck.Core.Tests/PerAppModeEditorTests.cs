using KeyPeck.Core;

namespace KeyPeck.Core.Tests;

public class PerAppModeEditorTests
{
    [Fact]
    public void BuildEntries_UnionsPerAppModesAndExtraSkipped_SortedAndNormalized()
    {
        var settings = new AppSettings
        {
            PerAppModes = new Dictionary<string, AppMode>
            {
                ["Notepad.EXE"] = AppMode.Full,
                ["chrome"] = AppMode.HintsOnly,
            },
            ExtraSkippedProcesses = new List<string> { "Calc.EXE", "notepad.exe", "   ", "mspaint", ".exe" },
        };
        settings.PerAppModes[" Zoom.EXE "] = AppMode.Skip;

        var entries = PerAppModeEditor.BuildEntries(settings);

        Assert.Equal(
            new[]
            {
                new KeyValuePair<string, AppMode>("calc", AppMode.Skip),
                new KeyValuePair<string, AppMode>("chrome", AppMode.HintsOnly),
                new KeyValuePair<string, AppMode>("mspaint", AppMode.Skip),
                new KeyValuePair<string, AppMode>("notepad", AppMode.Full),
                new KeyValuePair<string, AppMode>("zoom", AppMode.Skip),
            },
            entries);
    }

    [Fact]
    public void BuildEntries_ExplicitPerAppModesWinsOverExtraSkipped()
    {
        var settings = new AppSettings
        {
            PerAppModes = new Dictionary<string, AppMode>
            {
                ["notepad.exe"] = AppMode.HintsOnly,
                ["paint"] = AppMode.Full,
            },
            ExtraSkippedProcesses = new List<string> { "NOTEPAD", "paint.exe", "calc.exe" },
        };

        var entries = PerAppModeEditor.BuildEntries(settings);

        Assert.Equal(
            new[]
            {
                new KeyValuePair<string, AppMode>("calc", AppMode.Skip),
                new KeyValuePair<string, AppMode>("notepad", AppMode.HintsOnly),
                new KeyValuePair<string, AppMode>("paint", AppMode.Full),
            },
            entries);
    }

    [Fact]
    public void BuildEntries_EmptySettings_ReturnsEmpty()
    {
        var entries = PerAppModeEditor.BuildEntries(new AppSettings());

        Assert.Empty(entries);
    }

    [Fact]
    public void BuildEntries_NullSettings_Throws()
    {
        Assert.Throws<ArgumentNullException>(() => PerAppModeEditor.BuildEntries(null!));
    }

    [Fact]
    public void ApplyEntries_ReplacesPerAppModes_ClearsExtraSkipped_PreservesOtherFields()
    {
        var settings = new AppSettings
        {
            Profile = UserProfile.Safe,
            UseShiftF = false,
            UseAltSemicolon = false,
            SkipBrowsers = false,
            ExtraSkippedProcesses = new List<string> { "calc", "paint" },
            EnableScrollKeys = false,
            EnableCenterScrollKeys = false,
            EnableNavigationKeys = false,
            EnableFocusInput = false,
            CustomTriggers = new List<TriggerBinding>
            {
                new() { Chord = "Alt+J", Guarded = true },
            },
            PerAppModes = new Dictionary<string, AppMode>
            {
                ["old"] = AppMode.Full,
            },
            SubgridInNudge = false,
            BadgeScale = 1.5,
            AutoPauseForScreenReader = false,
            OnlyForeground = true,
            DebugLog = true,
        };
        var entries = new[]
        {
            new KeyValuePair<string, AppMode>(" Notepad.EXE ", AppMode.Full),
            new KeyValuePair<string, AppMode>("chrome", AppMode.HintsOnly),
            new KeyValuePair<string, AppMode>("paint.exe", AppMode.Skip),
            new KeyValuePair<string, AppMode>("   ", AppMode.Skip),
            new KeyValuePair<string, AppMode>("", AppMode.Full),
            new KeyValuePair<string, AppMode>(" .EXE ", AppMode.HintsOnly),
        };

        var updated = PerAppModeEditor.ApplyEntries(settings, entries);

        Assert.Equal(
            new[] { "chrome=HintsOnly", "notepad=Full", "paint=Skip" },
            updated.PerAppModes.OrderBy(p => p.Key, StringComparer.Ordinal).Select(p => $"{p.Key}={p.Value}"));
        Assert.Empty(updated.ExtraSkippedProcesses);
        Assert.Equal(UserProfile.Safe, updated.Profile);
        Assert.False(updated.UseShiftF);
        Assert.False(updated.UseAltSemicolon);
        Assert.False(updated.SkipBrowsers);
        Assert.False(updated.EnableScrollKeys);
        Assert.False(updated.EnableCenterScrollKeys);
        Assert.False(updated.EnableNavigationKeys);
        Assert.False(updated.EnableFocusInput);
        Assert.Equal(new[] { "Alt+J" }, updated.CustomTriggers.Select(t => t.Chord));
        Assert.True(updated.CustomTriggers[0].Guarded);
        Assert.False(updated.SubgridInNudge);
        Assert.Equal(1.5, updated.BadgeScale);
        Assert.False(updated.AutoPauseForScreenReader);
        Assert.True(updated.OnlyForeground);
        Assert.True(updated.DebugLog);

        // Input is not mutated.
        Assert.Equal(new[] { "old" }, settings.PerAppModes.Keys);
        Assert.Equal(new[] { "calc", "paint" }, settings.ExtraSkippedProcesses);
    }

    [Fact]
    public void ApplyEntries_DuplicateNormalizedKeys_LastEntryWins()
    {
        var entries = new[]
        {
            new KeyValuePair<string, AppMode>("Notepad.EXE", AppMode.Full),
            new KeyValuePair<string, AppMode>(" notepad ", AppMode.Skip),
        };

        var updated = PerAppModeEditor.ApplyEntries(new AppSettings(), entries);

        Assert.Equal(new[] { "notepad=Skip" }, updated.PerAppModes.Select(p => $"{p.Key}={p.Value}"));
    }

    [Fact]
    public void ApplyEntries_EmptyEntries_ClearsPerAppModesAndExtraSkipped()
    {
        var settings = new AppSettings
        {
            PerAppModes = new Dictionary<string, AppMode> { ["notepad"] = AppMode.Full },
            ExtraSkippedProcesses = new List<string> { "calc" },
            BadgeScale = 1.25,
        };

        var updated = PerAppModeEditor.ApplyEntries(settings, Array.Empty<KeyValuePair<string, AppMode>>());

        Assert.Empty(updated.PerAppModes);
        Assert.Empty(updated.ExtraSkippedProcesses);
        Assert.Equal(1.25, updated.BadgeScale);
        Assert.Equal(AppMode.Full, settings.PerAppModes["notepad"]);
        Assert.Equal(new[] { "calc" }, settings.ExtraSkippedProcesses);
    }

    [Fact]
    public void ApplyEntries_NullEntries_Throws()
    {
        Assert.Throws<ArgumentNullException>(() => PerAppModeEditor.ApplyEntries(new AppSettings(), null!));
    }

    [Fact]
    public void BuildEntriesThenApplyEntries_MigratesExtraSkippedAndKeepsExplicitModes()
    {
        var settings = new AppSettings
        {
            PerAppModes = new Dictionary<string, AppMode>
            {
                ["chrome"] = AppMode.HintsOnly,
                ["notepad"] = AppMode.Full,
                ["paint"] = AppMode.Skip,
            },
            ExtraSkippedProcesses = new List<string> { "calc.exe", "chrome" },
            Profile = UserProfile.Safe,
        };

        var updated = PerAppModeEditor.ApplyEntries(settings, PerAppModeEditor.BuildEntries(settings));

        Assert.Equal(
            new[] { "calc=Skip", "chrome=HintsOnly", "notepad=Full", "paint=Skip" },
            updated.PerAppModes.OrderBy(p => p.Key, StringComparer.Ordinal).Select(p => $"{p.Key}={p.Value}"));
        Assert.Empty(updated.ExtraSkippedProcesses);
        Assert.Equal(UserProfile.Safe, updated.Profile);
    }
}
