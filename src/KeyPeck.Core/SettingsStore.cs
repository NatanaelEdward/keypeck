using System.Text.Json;
using System.Text.Json.Serialization;

namespace KeyPeck.Core;

public sealed class SettingsStore
{
    private bool _recoveryReadOnly;

    public SettingsStore(string path)
    {
        Path = path;
    }

    public string Path { get; }

    public static string GetDefaultPath()
    {
        var root = Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData);
        return System.IO.Path.Combine(root, "KeyPeck", "settings.json");
    }

    public AppSettings Load() => Load(out _, out _);

    public AppSettings Load(out bool recoveredCorruptFile, out bool corruptBackupFailed)
    {
        recoveredCorruptFile = false;
        corruptBackupFailed = false;
        try
        {
            var json = File.ReadAllText(Path);
            var settings = JsonSerializer.Deserialize(json, SettingsJsonContext.Default.AppSettings);
            if (settings is null)
            {
                return RecoverCorruptFile(out recoveredCorruptFile, out corruptBackupFailed);
            }

            settings.Normalize();
            if (!settings.HasEnabledTrigger)
            {
                settings.UseShiftF = true;
            }

            return settings;
        }
        catch (Exception ex) when (ex is FileNotFoundException or DirectoryNotFoundException)
        {
            return new AppSettings { Profile = UserProfile.Safe };
        }
        catch (JsonException)
        {
            return RecoverCorruptFile(out recoveredCorruptFile, out corruptBackupFailed);
        }
    }

    public void Save(AppSettings settings)
    {
        if (_recoveryReadOnly)
        {
            throw new IOException("Settings are read-only because the corrupt settings file could not be backed up.");
        }

        settings.Normalize();
        if (!settings.HasEnabledTrigger)
        {
            settings.UseShiftF = true;
        }

        var directory = System.IO.Path.GetDirectoryName(Path);
        if (!string.IsNullOrEmpty(directory))
        {
            Directory.CreateDirectory(directory);
        }

        var json = JsonSerializer.Serialize(settings, SettingsJsonContext.Default.AppSettings);
        var tempPath = Path + ".tmp";
        try
        {
            var bytes = System.Text.Encoding.UTF8.GetBytes(json);
            using (var stream = new FileStream(tempPath, FileMode.Create, FileAccess.Write, FileShare.None))
            {
                stream.Write(bytes);
                stream.Flush(flushToDisk: true);
            }

            File.Move(tempPath, Path, overwrite: true);
        }
        finally
        {
            try
            {
                if (File.Exists(tempPath))
                {
                    File.Delete(tempPath);
                }
            }
            catch
            {
            }
        }
    }

    private AppSettings RecoverCorruptFile(out bool recoveredCorruptFile, out bool corruptBackupFailed)
    {
        recoveredCorruptFile = true;
        corruptBackupFailed = !TryBackupCorruptFile();
        if (corruptBackupFailed)
        {
            _recoveryReadOnly = true;
        }

        return new AppSettings { Profile = UserProfile.Safe };
    }

    private bool TryBackupCorruptFile()
    {
        try
        {
            if (!File.Exists(Path))
            {
                return false;
            }

            File.Copy(Path, Path + ".corrupt", overwrite: true);
            return true;
        }
        catch
        {
            return false;
        }
    }
}

[JsonSourceGenerationOptions(
    WriteIndented = true,
    PropertyNameCaseInsensitive = true,
    AllowTrailingCommas = true,
    ReadCommentHandling = JsonCommentHandling.Skip)]
[JsonSerializable(typeof(AppSettings))]
internal partial class SettingsJsonContext : JsonSerializerContext
{
}
