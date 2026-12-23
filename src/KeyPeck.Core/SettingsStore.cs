using System.Text.Json;
using System.Text.Json.Serialization;

namespace KeyPeck.Core;

public sealed class SettingsStore
{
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

    public AppSettings Load()
    {
        try
        {
            var json = File.ReadAllText(Path);
            var settings = JsonSerializer.Deserialize(json, SettingsJsonContext.Default.AppSettings) ?? new AppSettings();
            settings.ExtraSkippedProcesses = AppSettings.NormalizeProcesses(settings.ExtraSkippedProcesses);
            if (!settings.HasEnabledTrigger)
            {
                settings.UseShiftF = true;
            }

            return settings;
        }
        catch (Exception ex) when (ex is FileNotFoundException or DirectoryNotFoundException)
        {
            return new AppSettings();
        }
        catch (JsonException)
        {
            TryBackupCorruptFile();
            return new AppSettings();
        }
    }

    public void Save(AppSettings settings)
    {
        settings.ExtraSkippedProcesses = AppSettings.NormalizeProcesses(settings.ExtraSkippedProcesses);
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

    private void TryBackupCorruptFile()
    {
        try
        {
            if (File.Exists(Path))
            {
                File.Copy(Path, Path + ".corrupt", overwrite: true);
            }
        }
        catch
        {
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
