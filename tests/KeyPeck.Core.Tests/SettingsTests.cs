using KeyPeck.Core;

namespace KeyPeck.Core.Tests;

public class SettingsTests : IDisposable
{
    private readonly string _dir = Path.Combine(Path.GetTempPath(), "KeyPeckTests-" + Guid.NewGuid().ToString("N"));

    public SettingsTests()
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
    public void Defaults_AreExpected()
    {
        var settings = new AppSettings();
        Assert.True(settings.UseShiftF);
        Assert.True(settings.UseAltSemicolon);
        Assert.True(settings.SkipBrowsers);
        Assert.Empty(settings.ExtraSkippedProcesses);
    }

    [Fact]
    public void Load_MissingFile_ReturnsDefaults()
    {
        var loaded = new SettingsStore(SettingsPath).Load();
        Assert.Equal(UserProfile.Safe, loaded.Profile);
        Assert.True(loaded.UseShiftF);
        Assert.True(loaded.UseAltSemicolon);
        Assert.True(loaded.SkipBrowsers);
        Assert.Empty(loaded.ExtraSkippedProcesses);
    }

    [Theory]
    [InlineData("{ \"UseShiftF\": tru")]
    [InlineData("null")]
    public void Load_CorruptJson_UsesSafeAndPreservesBytes(string corruptJson)
    {
        var originalBytes = System.Text.Encoding.UTF8.GetBytes(corruptJson);
        File.WriteAllBytes(SettingsPath, originalBytes);
        var store = new SettingsStore(SettingsPath);

        var loaded = store.Load(out var recovered, out var backupFailed);

        Assert.True(recovered);
        Assert.False(backupFailed);
        Assert.Equal(UserProfile.Safe, loaded.Profile);
        Assert.True(loaded.UseShiftF);
        Assert.True(loaded.UseAltSemicolon);
        Assert.True(loaded.SkipBrowsers);
        Assert.Empty(loaded.ExtraSkippedProcesses);
        Assert.Equal(originalBytes, File.ReadAllBytes(SettingsPath));
        Assert.Equal(originalBytes, File.ReadAllBytes(SettingsPath + ".corrupt"));
        Assert.True(File.Exists(SettingsPath));
    }

    [Fact]
    public void Load_CorruptJson_BackupFailure_ReturnsSafeReadOnlyAndPreservesOriginal()
    {
        var originalBytes = System.Text.Encoding.UTF8.GetBytes("{ \"UseShiftF\": tru");
        File.WriteAllBytes(SettingsPath, originalBytes);
        Directory.CreateDirectory(SettingsPath + ".corrupt");
        var store = new SettingsStore(SettingsPath);

        var loaded = store.Load(out var recovered, out var backupFailed);

        Assert.True(recovered);
        Assert.True(backupFailed);
        Assert.Equal(UserProfile.Safe, loaded.Profile);
        Assert.Equal(originalBytes, File.ReadAllBytes(SettingsPath));
        Assert.Throws<IOException>(() => store.Save(new AppSettings { Profile = UserProfile.Full }));
        Assert.Equal(originalBytes, File.ReadAllBytes(SettingsPath));
    }

    [Fact]
    public void Load_EmptyObject_KeepsLegacyFullProfile()
    {
        File.WriteAllText(SettingsPath, "{}");
        var loaded = new SettingsStore(SettingsPath).Load(out var recovered, out var backupFailed);
        Assert.False(recovered);
        Assert.False(backupFailed);
        Assert.Equal(UserProfile.Full, loaded.Profile);
    }

    [Fact]
    public void Load_ExplicitFullAndSafe_ArePreserved()
    {
        File.WriteAllText(SettingsPath, "{\"Profile\":\"Full\",\"UseShiftF\":true,\"UseAltSemicolon\":false}");
        var full = new SettingsStore(SettingsPath).Load();
        Assert.Equal(UserProfile.Full, full.Profile);
        Assert.True(full.UseShiftF);
        Assert.False(full.UseAltSemicolon);

        File.WriteAllText(SettingsPath, "{\"Profile\":\"Safe\",\"UseShiftF\":false,\"UseAltSemicolon\":true}");
        var safe = new SettingsStore(SettingsPath).Load();
        Assert.Equal(UserProfile.Safe, safe.Profile);
        Assert.False(safe.UseShiftF);
        Assert.True(safe.UseAltSemicolon);
    }

    [Fact]
    public void Load_ValidFile_DoesNotCreateCorruptBackup()
    {
        var store = new SettingsStore(SettingsPath);
        store.Save(new AppSettings { UseShiftF = false, UseAltSemicolon = true });
        var loaded = store.Load();
        Assert.False(loaded.UseShiftF);
        Assert.True(loaded.UseAltSemicolon);
        Assert.False(File.Exists(SettingsPath + ".corrupt"));
    }

    [Fact]
    public void Load_LockedFile_ThrowsIOException()
    {
        File.WriteAllText(SettingsPath, "{\"UseShiftF\":false}");
        using var locked = new FileStream(SettingsPath, FileMode.Open, FileAccess.ReadWrite, FileShare.None);
        Assert.ThrowsAny<IOException>(() => new SettingsStore(SettingsPath).Load());
    }

    [Fact]
    public void Load_DirectoryAtSettingsPath_ThrowsInsteadOfReturningDefaults()
    {
        var directoryPath = Path.Combine(_dir, "settings-dir");
        Directory.CreateDirectory(directoryPath);
        var exception = Record.Exception(() => new SettingsStore(directoryPath).Load());
        Assert.NotNull(exception);
        Assert.True(
            exception is UnauthorizedAccessException or IOException,
            "Expected UnauthorizedAccessException or IOException, got " + exception!.GetType().Name);
    }

    [Fact]
    public void Save_JsonOmitsComputedHasEnabledTrigger()
    {
        new SettingsStore(SettingsPath).Save(new AppSettings());
        var json = File.ReadAllText(SettingsPath);
        Assert.DoesNotContain("HasEnabledTrigger", json, StringComparison.Ordinal);
        Assert.Contains("\"UseShiftF\"", json, StringComparison.Ordinal);
    }

    [Fact]
    public void Save_ReplacesExistingFileAndLeavesNoTemporaryFile()
    {
        var store = new SettingsStore(SettingsPath);
        store.Save(new AppSettings { UseShiftF = true });
        store.Save(new AppSettings { UseShiftF = false, UseAltSemicolon = true });
        Assert.False(File.Exists(SettingsPath + ".tmp"));
        var loaded = store.Load();
        Assert.False(loaded.UseShiftF);
        Assert.True(loaded.UseAltSemicolon);
    }

    [Fact]
    public void Load_BothTriggersDisabled_NormalizesToShiftF()
    {
        File.WriteAllText(SettingsPath, "{\"UseShiftF\":false,\"UseAltSemicolon\":false}");
        var loaded = new SettingsStore(SettingsPath).Load();
        Assert.True(loaded.UseShiftF);
        Assert.False(loaded.UseAltSemicolon);
    }

    [Fact]
    public void Save_LeavesNoTemporaryFile()
    {
        var store = new SettingsStore(SettingsPath);
        store.Save(new AppSettings());
        Assert.False(File.Exists(SettingsPath + ".tmp"));
        Assert.True(File.Exists(SettingsPath));
    }

    [Fact]
    public void Save_LockedTarget_FailsWithoutOverwritingOrLeavingTempFile()
    {
        var store = new SettingsStore(SettingsPath);
        store.Save(new AppSettings { Profile = UserProfile.Safe, UseShiftF = true });
        var originalBytes = File.ReadAllBytes(SettingsPath);
        using (var locked = new FileStream(SettingsPath, FileMode.Open, FileAccess.ReadWrite, FileShare.None))
        {
            Assert.ThrowsAny<Exception>(() => store.Save(new AppSettings { Profile = UserProfile.Full }));
        }

        Assert.Equal(originalBytes, File.ReadAllBytes(SettingsPath));
        Assert.False(File.Exists(SettingsPath + ".tmp"));
    }

    [Fact]
    public void ExtraSkippedProcesses_NullAssignment_BecomesEmpty()
    {
        var settings = new AppSettings { ExtraSkippedProcesses = null! };
        Assert.Empty(settings.ExtraSkippedProcesses);
        Assert.False(settings.ShouldSkipProcess(null));
        Assert.False(settings.ShouldSkipProcess("   "));
    }

    [Fact]
    public void SaveThenLoad_RoundTripsAndNormalizesProcesses()
    {
        var store = new SettingsStore(SettingsPath);
        var settings = new AppSettings
        {
            UseShiftF = false,
            UseAltSemicolon = true,
            SkipBrowsers = false,
            ExtraSkippedProcesses = new List<string> { " Notepad.exe ", "CALC", "", "notepad", "  " },
        };

        store.Save(settings);
        var loaded = store.Load();

        Assert.False(loaded.UseShiftF);
        Assert.True(loaded.UseAltSemicolon);
        Assert.False(loaded.SkipBrowsers);
        Assert.Equal(new[] { "notepad", "calc" }, loaded.ExtraSkippedProcesses);
    }

    [Fact]
    public void Save_CreatesMissingDirectory()
    {
        var nested = Path.Combine(_dir, "a", "b", "settings.json");
        var store = new SettingsStore(nested);
        store.Save(new AppSettings { UseShiftF = false });
        Assert.True(File.Exists(nested));
        Assert.False(store.Load().UseShiftF);
    }

    [Fact]
    public void ShouldSkipProcess_BrowsersSkippedWhenToggleOn()
    {
        var settings = new AppSettings { SkipBrowsers = true };
        Assert.True(settings.ShouldSkipProcess("chrome"));
        Assert.True(settings.ShouldSkipProcess("Chrome.EXE"));
        Assert.True(settings.ShouldSkipProcess("msedge"));
        Assert.True(settings.ShouldSkipProcess("firefox"));
        Assert.True(settings.ShouldSkipProcess("brave"));
        Assert.True(settings.ShouldSkipProcess("opera"));
        Assert.True(settings.ShouldSkipProcess("vivaldi"));
        Assert.False(settings.ShouldSkipProcess("notepad"));
        Assert.False(settings.ShouldSkipProcess(""));
    }

    [Fact]
    public void ShouldSkipProcess_BrowsersNotSkippedWhenToggleOff()
    {
        var settings = new AppSettings { SkipBrowsers = false };
        Assert.False(settings.ShouldSkipProcess("chrome"));
        Assert.False(settings.ShouldSkipProcess("msedge"));
    }

    [Fact]
    public void ShouldSkipProcess_ExtraProcessesAlwaysSkipped()
    {
        var settings = new AppSettings
        {
            SkipBrowsers = false,
            ExtraSkippedProcesses = new List<string> { "Notepad.exe", "calc" },
        };
        Assert.True(settings.ShouldSkipProcess("notepad"));
        Assert.True(settings.ShouldSkipProcess("NOTEPAD.EXE"));
        Assert.True(settings.ShouldSkipProcess("calc"));
        Assert.False(settings.ShouldSkipProcess("chrome"));
    }

    [Fact]
    public void ShouldSkipProcess_InPlaceListMutation_IsHonored()
    {
        var settings = new AppSettings { SkipBrowsers = false };
        Assert.False(settings.ShouldSkipProcess("notepad"));
        settings.ExtraSkippedProcesses.Add(" Notepad.exe ");
        Assert.True(settings.ShouldSkipProcess("notepad"));
        settings.ExtraSkippedProcesses[0] = "calc";
        Assert.False(settings.ShouldSkipProcess("notepad"));
        Assert.True(settings.ShouldSkipProcess("calc"));
    }

    [Fact]
    public void Save_BothTriggersDisabled_NormalizesShiftFOn()
    {
        var store = new SettingsStore(SettingsPath);
        store.Save(new AppSettings { UseShiftF = false, UseAltSemicolon = false });
        var loaded = store.Load();
        Assert.True(loaded.UseShiftF);
        Assert.False(loaded.UseAltSemicolon);
    }

    [Fact]
    public void GetDefaultPath_EndsWithAppFolderAndSettingsJson()
    {
        var path = SettingsStore.GetDefaultPath();
        Assert.EndsWith(Path.Combine("KeyPeck", "settings.json"), path);
    }
}
