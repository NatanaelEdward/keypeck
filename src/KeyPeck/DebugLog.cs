using System.IO;

namespace KeyPeck;

internal static class DebugLog
{
    private static readonly bool Enabled = Environment.GetEnvironmentVariable("KEYPECK_DEBUG") == "1";
    private static readonly string LogPath = Path.Combine(Path.GetTempPath(), "KeyPeck-debug.log");

    public static void Write(string message)
    {
        if (!Enabled)
        {
            return;
        }

        try
        {
            File.AppendAllText(LogPath, $"{DateTime.Now:HH:mm:ss.fff} {message}{Environment.NewLine}");
        }
        catch
        {
        }
    }
}
