using System.Diagnostics;
using KeyPeck.Core;

namespace KeyPeck;

// Worker-only: process enumeration is too slow for the keyboard hook path.
internal static class ScreenReaderDetector
{
    private const long RefreshIntervalMs = 5000;
    private static readonly object Gate = new();
    private static long _nextScanTicks;
    private static bool _running;

    public static bool IsRunning()
    {
        lock (Gate)
        {
            var now = Environment.TickCount64;
            if (now < _nextScanTicks)
            {
                return _running;
            }

            _running = Scan();
            _nextScanTicks = Environment.TickCount64 + RefreshIntervalMs;
            return _running;
        }
    }

    private static bool Scan()
    {
        Process[] processes;
        try
        {
            processes = Process.GetProcesses();
        }
        catch
        {
            return false;
        }

        var found = false;
        foreach (var process in processes)
        {
            try
            {
                using (process)
                {
                    if (!found && ContextDetectors.IsScreenReader(process.ProcessName))
                    {
                        found = true;
                    }
                }
            }
            catch
            {
            }
        }

        return found;
    }
}
