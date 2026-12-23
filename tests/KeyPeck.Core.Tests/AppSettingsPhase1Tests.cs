using System.Text.Json;
using KeyPeck.Core;

namespace KeyPeck.Core.Tests;

public class AppSettingsPhase1Tests : IDisposable
{
    private readonly string _dir = Path.Combine(Path.GetTempPath(), "KeyPeckPhase1Tests-" + Guid.NewGuid().ToString("N"));

    public AppSettingsPhase1Tests()
    {
        Directory.CreateDirectory(_dir);
    }

    public void Dispose()
    {
        try
        {
            Directory.Delete(_dir, recursive: true);
        }
        catch
        {
        }
    }

    private string SettingsPath => Path.Combine(_dir, "settings.json");

    [Fact]
    public void NewSettings_DefaultProfileIsFull_ButLoadMissingFileReturnsSafe()
    {
        Assert.Equal(UserProfile.Full, new AppSettings().Profile);

        var loaded = new SettingsStore(SettingsPath).Load();
        Assert.Equal(UserProfile.Safe, loaded.Profile);
        Assert.True(loaded.UseShiftF);
        Assert.True(loaded.UseAltSemicolon);
    }

    [Fact]
    public void ExistingJsonWithoutProfile_MigratesToFull()
    {
        File.WriteAllText(SettingsPath, "{\"UseShiftF\":true,\"UseAltSemicolon\":true}");
        var loaded = new SettingsStore(SettingsPath).Load();
        Assert.Equal(UserProfile.Full, loaded.Profile);
        Assert.True(loaded.UseShiftF);
        Assert.True(loaded.UseAltSemicolon);
    }

    [Fact]
    public void ExistingJsonWithSafeProfile_StaysSafe()
    {
        File.WriteAllText(SettingsPath, "{\"Profile\":\"Safe\",\"UseShiftF\":true,\"UseAltSemicolon\":true}");
        var store = new SettingsStore(SettingsPath);
        var loaded = store.Load();
        Assert.Equal(UserProfile.Safe, loaded.Profile);

        store.Save(loaded);
        Assert.Contains("\"Profile\": \"Safe\"", File.ReadAllText(SettingsPath), StringComparison.Ordinal);
    }

    [Fact]
    public void AppMode_Resolution_Precedence()
    {
        var explicitWins = new AppSettings
        {
            SkipBrowsers = true,
            ExtraSkippedProcesses = new List<string> { "chrome" },
            PerAppModes = new Dictionary<string, AppMode> { ["Chrome.EXE"] = AppMode.HintsOnly },
        };
        Assert.Equal(AppMode.HintsOnly, explicitWins.GetExplicitAppMode(" CHROME "));
        Assert.Equal(AppMode.HintsOnly, explicitWins.GetExplicitAppMode("Chrome.EXE"));
        Assert.False(explicitWins.ShouldSkipProcess("chrome"));

        var explicitFull = new AppSettings
        {
            SkipBrowsers = true,
            PerAppModes = new Dictionary<string, AppMode> { ["chrome"] = AppMode.Full },
        };
        Assert.Equal(AppMode.Full, explicitFull.GetExplicitAppMode("chrome"));
        Assert.False(explicitFull.ShouldSkipProcess("chrome"));

        var extraWins = new AppSettings
        {
            SkipBrowsers = false,
            ExtraSkippedProcesses = new List<string> { "Notepad.EXE" },
        };
        Assert.Equal(AppMode.Skip, extraWins.GetExplicitAppMode(" notepad "));
        Assert.True(extraWins.ShouldSkipProcess("Notepad.EXE"));
        extraWins.SetAppMode("notepad", AppMode.Full);
        Assert.Equal(AppMode.Full, extraWins.GetExplicitAppMode("notepad"));
        Assert.False(extraWins.ShouldSkipProcess("notepad"));

        var browserSkip = new AppSettings { SkipBrowsers = true };
        Assert.Equal(AppMode.Skip, browserSkip.GetExplicitAppMode("Chrome.EXE"));
        Assert.True(browserSkip.ShouldSkipProcess("chrome"));

        var noExplicit = new AppSettings { SkipBrowsers = true, Profile = UserProfile.Safe };
        Assert.Null(noExplicit.GetExplicitAppMode("notepad"));
        Assert.False(noExplicit.ShouldSkipProcess("notepad"));
        Assert.Null(noExplicit.GetExplicitAppMode(null));
        Assert.Null(noExplicit.GetExplicitAppMode(""));
        Assert.Null(noExplicit.GetExplicitAppMode("   "));
        Assert.False(noExplicit.ShouldSkipProcess(null));
        Assert.False(noExplicit.ShouldSkipProcess(""));
    }

    [Fact]
    public void PerAppModes_SetAndNormalize()
    {
        var settings = new AppSettings
        {
            PerAppModes = new Dictionary<string, AppMode>
            {
                [" Chrome.EXE "] = AppMode.HintsOnly,
                ["CHROME"] = AppMode.Skip,
                ["   "] = AppMode.Full,
                [""] = AppMode.Skip,
                ["Notepad.exe"] = AppMode.Full,
            },
        };
        Assert.Equal(2, settings.PerAppModes.Count);
        Assert.Equal(AppMode.Skip, settings.PerAppModes["chrome"]);
        Assert.Equal(AppMode.Full, settings.PerAppModes["notepad"]);
        Assert.False(settings.PerAppModes.ContainsKey(""));

        settings.SetAppMode(" ZEN.EXE ", AppMode.HintsOnly);
        settings.SetAppMode("", AppMode.Skip);
        settings.SetAppMode(null, AppMode.Skip);
        settings.SetAppMode("   ", AppMode.Skip);
        Assert.Equal(3, settings.PerAppModes.Count);
        Assert.Equal(AppMode.HintsOnly, settings.PerAppModes["zen"]);
        Assert.Equal(AppMode.HintsOnly, settings.GetExplicitAppMode("zen.exe"));

        settings.SetAppMode("Chrome.EXE", AppMode.Full);
        Assert.Equal(3, settings.PerAppModes.Count);
        Assert.Equal(AppMode.Full, settings.PerAppModes["chrome"]);
        Assert.All(settings.PerAppModes.Keys, key => Assert.Equal(key.ToLowerInvariant(), key));

        settings.PerAppModes[" Firefox.EXE "] = AppMode.HintsOnly;
        var store = new SettingsStore(SettingsPath);
        store.Save(settings);
        var loaded = store.Load();
        Assert.Equal(AppMode.HintsOnly, loaded.GetExplicitAppMode("firefox"));
        Assert.True(loaded.PerAppModes.ContainsKey("firefox"));
        Assert.False(loaded.PerAppModes.ContainsKey(" Firefox.EXE "));
        Assert.Equal(4, loaded.PerAppModes.Count);
    }

    [Theory]
    [InlineData("chromium")]
    [InlineData("arc")]
    [InlineData("zen")]
    [InlineData("floorp")]
    [InlineData("librewolf")]
    [InlineData("waterfox")]
    [InlineData("thorium")]
    public void BrowserForks_AreSkippedWhenToggleOn(string process)
    {
        var on = new AppSettings { SkipBrowsers = true };
        Assert.Equal(AppMode.Skip, on.GetExplicitAppMode(process + ".EXE"));
        Assert.True(on.ShouldSkipProcess(process));

        var off = new AppSettings { SkipBrowsers = false };
        Assert.Null(off.GetExplicitAppMode(process));
        Assert.False(off.ShouldSkipProcess(process));

        var offExplicit = new AppSettings { SkipBrowsers = false };
        offExplicit.SetAppMode(process, AppMode.Skip);
        Assert.Equal(AppMode.Skip, offExplicit.GetExplicitAppMode(process));
        Assert.True(offExplicit.ShouldSkipProcess(process));
    }

    [Fact]
    public void GlobalAction_Flags_ProfileAndToggles()
    {
        var safe = new AppSettings { Profile = UserProfile.Safe };
        Assert.True(safe.EnableScrollKeys);
        Assert.True(safe.EnableCenterScrollKeys);
        Assert.True(safe.EnableNavigationKeys);
        Assert.True(safe.EnableFocusInput);
        Assert.False(safe.IsGlobalActionEnabled(GlobalAction.ScrollDown));
        Assert.False(safe.IsGlobalActionEnabled(GlobalAction.ScrollUp));
        Assert.False(safe.IsGlobalActionEnabled(GlobalAction.ScrollCenteredDown));
        Assert.False(safe.IsGlobalActionEnabled(GlobalAction.ScrollCenteredUp));
        Assert.False(safe.IsGlobalActionEnabled(GlobalAction.FocusInput));
        Assert.False(safe.IsGlobalActionEnabled(GlobalAction.GoBack));
        Assert.False(safe.IsGlobalActionEnabled(GlobalAction.GoForward));
        Assert.True(safe.IsGlobalActionEnabled(GlobalAction.Pause));

        var full = new AppSettings { Profile = UserProfile.Full };
        foreach (var action in Enum.GetValues<GlobalAction>())
        {
            Assert.True(full.IsGlobalActionEnabled(action), action.ToString());
        }

        full.EnableScrollKeys = false;
        Assert.False(full.IsGlobalActionEnabled(GlobalAction.ScrollDown));
        Assert.False(full.IsGlobalActionEnabled(GlobalAction.ScrollUp));
        Assert.True(full.IsGlobalActionEnabled(GlobalAction.ScrollCenteredDown));
        Assert.True(full.IsGlobalActionEnabled(GlobalAction.ScrollCenteredUp));
        Assert.True(full.IsGlobalActionEnabled(GlobalAction.FocusInput));
        Assert.True(full.IsGlobalActionEnabled(GlobalAction.GoBack));
        Assert.True(full.IsGlobalActionEnabled(GlobalAction.GoForward));
        Assert.True(full.IsGlobalActionEnabled(GlobalAction.Pause));

        full.EnableCenterScrollKeys = false;
        Assert.False(full.IsGlobalActionEnabled(GlobalAction.ScrollCenteredDown));
        Assert.False(full.IsGlobalActionEnabled(GlobalAction.ScrollCenteredUp));
        Assert.True(full.IsGlobalActionEnabled(GlobalAction.FocusInput));

        full.EnableNavigationKeys = false;
        Assert.False(full.IsGlobalActionEnabled(GlobalAction.GoBack));
        Assert.False(full.IsGlobalActionEnabled(GlobalAction.GoForward));
        Assert.True(full.IsGlobalActionEnabled(GlobalAction.FocusInput));

        full.EnableFocusInput = false;
        Assert.False(full.IsGlobalActionEnabled(GlobalAction.FocusInput));
        Assert.True(full.IsGlobalActionEnabled(GlobalAction.Pause));
    }

    [Fact]
    public void CustomTriggers_NormalizeAndCountAsEnabledTrigger()
    {
        var settings = new AppSettings
        {
            UseShiftF = false,
            UseAltSemicolon = false,
            CustomTriggers = new List<TriggerBinding>
            {
                new() { Chord = "  g i ", Guarded = true },
                new() { Chord = "" },
                new() { Chord = "   ", Guarded = true },
                new() { Chord = "G I" },
                new() { Chord = " Alt+J " },
            },
        };

        Assert.True(settings.HasEnabledTrigger);
        var bindings = settings.GetTriggerBindings();
        Assert.Equal(new[] { "g i", "Alt+J" }, bindings.Select(b => b.Chord).ToArray());
        Assert.True(bindings[0].Guarded);
        Assert.False(bindings[1].Guarded);

        settings.Normalize();
        Assert.Equal(2, settings.CustomTriggers.Count);
        Assert.Equal("g i", settings.CustomTriggers[0].Chord);
        Assert.True(settings.CustomTriggers[0].Guarded);
        Assert.Equal("Alt+J", settings.CustomTriggers[1].Chord);
        Assert.False(settings.CustomTriggers[1].Guarded);

        var store = new SettingsStore(SettingsPath);
        store.Save(settings);
        var loaded = store.Load();
        Assert.False(loaded.UseShiftF);
        Assert.False(loaded.UseAltSemicolon);
        Assert.True(loaded.HasEnabledTrigger);
        Assert.Equal(new[] { "g i", "Alt+J" }, loaded.GetTriggerBindings().Select(b => b.Chord).ToArray());

        var invalidOnly = new AppSettings
        {
            UseShiftF = false,
            UseAltSemicolon = false,
            CustomTriggers = new List<TriggerBinding> { new() { Chord = "  " }, new() { Chord = "" } },
        };
        Assert.False(invalidOnly.HasEnabledTrigger);
        Assert.Empty(invalidOnly.GetTriggerBindings());

        File.WriteAllText(
            SettingsPath,
            "{\"UseShiftF\":false,\"UseAltSemicolon\":false,\"CustomTriggers\":[{\"Chord\":\"  \"},{\"Chord\":\"\"}]}");
        var noValid = store.Load();
        Assert.True(noValid.UseShiftF);
        Assert.False(noValid.UseAltSemicolon);
    }

    [Fact]
    public void CustomTriggers_MalformedOnly_DoesNotCountAsEnabledTrigger()
    {
        var malformed = new AppSettings
        {
            UseShiftF = false,
            UseAltSemicolon = false,
            CustomTriggers = new List<TriggerBinding>
            {
                new() { Chord = "Alt+Qq" },
                new() { Chord = "g i" },
                new() { Chord = "Ctrl+" },
            },
        };
        Assert.False(malformed.HasEnabledTrigger);

        var store = new SettingsStore(SettingsPath);
        store.Save(malformed);
        Assert.True(malformed.UseShiftF);
        Assert.False(malformed.UseAltSemicolon);

        File.WriteAllText(
            SettingsPath,
            "{\"UseShiftF\":false,\"UseAltSemicolon\":false,\"CustomTriggers\":[{\"Chord\":\"Alt+Qq\"}]}");
        var loaded = store.Load();
        Assert.True(loaded.UseShiftF);
        Assert.False(loaded.UseAltSemicolon);
    }

    [Fact]
    public void GetTriggerBindings_IncludesEnabledBuiltInsWithGuard()
    {
        var settings = new AppSettings();
        var bindings = settings.GetTriggerBindings();
        Assert.Equal(2, bindings.Count);
        Assert.Equal("Shift+F", bindings[0].Chord);
        Assert.True(bindings[0].Guarded);
        Assert.Equal("Alt+;", bindings[1].Chord);
        Assert.False(bindings[1].Guarded);

        settings.UseShiftF = false;
        Assert.Equal(new[] { "Alt+;" }, settings.GetTriggerBindings().Select(b => b.Chord).ToArray());
    }

    [Fact]
    public void BadgeScale_ClampsToRange()
    {
        var settings = new AppSettings { BadgeScale = 0.5 };
        settings.Normalize();
        Assert.Equal(0.8, settings.BadgeScale);

        settings.BadgeScale = 3;
        settings.Normalize();
        Assert.Equal(2.0, settings.BadgeScale);

        settings.BadgeScale = 1.25;
        settings.Normalize();
        Assert.Equal(1.25, settings.BadgeScale);

        settings.BadgeScale = double.NaN;
        settings.Normalize();
        Assert.Equal(1.0, settings.BadgeScale);

        settings.BadgeScale = double.PositiveInfinity;
        settings.Normalize();
        Assert.Equal(1.0, settings.BadgeScale);

        settings.BadgeScale = double.NegativeInfinity;
        settings.Normalize();
        Assert.Equal(1.0, settings.BadgeScale);

        File.WriteAllText(SettingsPath, "{\"BadgeScale\":9}");
        var loaded = new SettingsStore(SettingsPath).Load();
        Assert.Equal(2.0, loaded.BadgeScale);
    }

    [Fact]
    public void Subgrid_AutoPauseScreenReader_OnlyForeground_DebugLog_Defaults()
    {
        var settings = new AppSettings();
        Assert.True(settings.SubgridInNudge);
        Assert.True(settings.AutoPauseForScreenReader);
        Assert.False(settings.OnlyForeground);
        Assert.False(settings.DebugLog);
    }

    [Fact]
    public void Clone_IsDeepCopy()
    {
        var original = new AppSettings
        {
            Profile = UserProfile.Safe,
            ExtraSkippedProcesses = new List<string> { "notepad" },
            PerAppModes = new Dictionary<string, AppMode> { ["chrome"] = AppMode.Skip },
            CustomTriggers = new List<TriggerBinding> { new() { Chord = "gi", Guarded = true } },
        };

        var clone = original.Clone();
        Assert.Equal(UserProfile.Safe, clone.Profile);
        Assert.Equal(original.ExtraSkippedProcesses, clone.ExtraSkippedProcesses);
        Assert.Equal(original.PerAppModes, clone.PerAppModes);
        Assert.Equal(original.CustomTriggers.Select(b => (b.Chord, b.Guarded)), clone.CustomTriggers.Select(b => (b.Chord, b.Guarded)));
        Assert.NotSame(original.ExtraSkippedProcesses, clone.ExtraSkippedProcesses);
        Assert.NotSame(original.PerAppModes, clone.PerAppModes);
        Assert.NotSame(original.CustomTriggers, clone.CustomTriggers);
        Assert.NotSame(original.CustomTriggers[0], clone.CustomTriggers[0]);

        clone.ExtraSkippedProcesses.Add("calc");
        clone.PerAppModes["zen"] = AppMode.Full;
        clone.CustomTriggers[0].Chord = "changed";
        clone.CustomTriggers.Add(new TriggerBinding { Chord = "Alt+J" });

        Assert.Equal(new[] { "notepad" }, original.ExtraSkippedProcesses);
        Assert.Equal(new[] { "chrome" }, original.PerAppModes.Keys);
        Assert.Single(original.CustomTriggers);
        Assert.Equal("gi", original.CustomTriggers[0].Chord);
        Assert.True(original.CustomTriggers[0].Guarded);
    }

    [Fact]
    public void Json_OmitsComputedProperties()
    {
        var settings = new AppSettings
        {
            Profile = UserProfile.Safe,
            PerAppModes = new Dictionary<string, AppMode> { ["chrome"] = AppMode.HintsOnly },
            CustomTriggers = new List<TriggerBinding> { new() { Chord = "gi", Guarded = true } },
        };
        new SettingsStore(SettingsPath).Save(settings);
        var json = File.ReadAllText(SettingsPath);

        Assert.DoesNotContain("HasEnabledTrigger", json, StringComparison.Ordinal);
        Assert.DoesNotContain("\"Profile\": 0", json, StringComparison.Ordinal);
        Assert.DoesNotContain("\"Profile\": 1", json, StringComparison.Ordinal);
        Assert.DoesNotContain("\"chrome\": 1", json, StringComparison.Ordinal);

        using var doc = JsonDocument.Parse(json);
        var root = doc.RootElement;
        Assert.Equal(JsonValueKind.String, root.GetProperty("Profile").ValueKind);
        Assert.Equal("Safe", root.GetProperty("Profile").GetString());
        Assert.Equal(JsonValueKind.String, root.GetProperty("PerAppModes").GetProperty("chrome").ValueKind);
        Assert.Equal("HintsOnly", root.GetProperty("PerAppModes").GetProperty("chrome").GetString());
        Assert.Equal("gi", root.GetProperty("CustomTriggers")[0].GetProperty("Chord").GetString());
        Assert.True(root.GetProperty("CustomTriggers")[0].GetProperty("Guarded").GetBoolean());
    }
}
