using System.Collections.Concurrent;
using System.Diagnostics;
using VimiumDesktop.Core;

namespace VimiumDesktop;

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
        if (Cache.TryGetValue(pid, out var entry) && now - entry.Ticks < 2000)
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

        Cache[pid] = (name, now);
        return name;
    }
}
