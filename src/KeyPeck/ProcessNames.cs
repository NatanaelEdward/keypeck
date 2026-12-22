using System.Collections.Concurrent;
using System.Diagnostics;
using KeyPeck.Core;

namespace KeyPeck;

internal static class ProcessNames
{
    private static readonly ConcurrentDictionary<int, (string Name, long Ticks)> Cache = new();

    public static string GetName(int pid)
    {
        if (pid <= 0)
        {
            return string.Empty;
        }

        var now = Environment.TickCount64;
        if (Cache.TryGetValue(pid, out var entry) && now - entry.Ticks < 30000)
        {
            return entry.Name;
        }

        var name = string.Empty;
        try
        {
            using var process = Process.GetProcessById(pid);
            name = AppSettings.NormalizeProcessName(process.ProcessName);
        }
        catch
        {
            name = string.Empty;
        }

        if (Cache.Count > 256)
        {
            Cache.Clear();
        }

        Cache[pid] = (name, now);
        return name;
    }
}
