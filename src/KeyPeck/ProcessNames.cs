using System.Collections.Concurrent;
using System.Diagnostics;
using KeyPeck.Core;
using KeyPeck.Native;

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
        var startTicks = TryGetStartTicks(pid);
        if (Cache.TryGetValue(pid, out var entry)
            && ProcessNameCachePolicy.IsHit(entry, startTicks, now))
        {
            return entry.Name;
        }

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
            if (process != null && !startTicks.HasValue)
            {
                try
                {
                    startTicks = process.StartTime.ToFileTimeUtc();
                }
                catch
                {
                }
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

    private static long? TryGetStartTicks(int pid)
    {
        var handle = NativeMethods.OpenProcess(NativeMethods.PROCESS_QUERY_LIMITED_INFORMATION, false, (uint)pid);
        if (handle == IntPtr.Zero)
        {
            return null;
        }

        try
        {
            return NativeMethods.GetProcessTimes(handle, out var creationTime, out _, out _, out _)
                ? creationTime
                : null;
        }
        finally
        {
            NativeMethods.CloseHandle(handle);
        }
    }
}
