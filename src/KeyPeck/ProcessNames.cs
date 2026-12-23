using System.Collections.Concurrent;
using System.Diagnostics;
using KeyPeck.Core;

namespace KeyPeck;

internal static class ProcessNames
{
    private static readonly ConcurrentDictionary<int, ProcessNameCacheEntry> Cache = new();

    public static string GetName(int pid)
    {
        if (pid <= 0)
        {
            return string.Empty;
        }

        var now = Environment.TickCount64;
        Process? process = null;
        try
        {
            process = Process.GetProcessById(pid);
        }
        catch
        {
        }

        using (process)
        {
            long? startTicks = null;
            if (process != null)
            {
                try
                {
                    startTicks = process.StartTime.Ticks;
                }
                catch
                {
                }
            }

            if (Cache.TryGetValue(pid, out var entry)
                && ProcessNameCachePolicy.IsHit(entry, startTicks, now))
            {
                return entry.Name;
            }

            var name = string.Empty;
            if (process != null)
            {
                try
                {
                    name = AppSettings.NormalizeProcessName(process.ProcessName);
                }
                catch
                {
                }
            }

            if (Cache.Count > 256)
            {
                Cache.Clear();
            }

            Cache[pid] = new ProcessNameCacheEntry(name, startTicks, now);
            return name;
        }
    }
}
