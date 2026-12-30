using System.IO;
using System.Text;
using KeyPeck.Core;

namespace KeyPeck;

internal static class DebugLog
{
    private const int Capacity = 4096;
    private const int BatchSize = 64;

    private static readonly bool EnvEnabled = Environment.GetEnvironmentVariable("KEYPECK_DEBUG") == "1";
    private static volatile bool _enabled = EnvEnabled;
    private static readonly string LogPath = Path.Combine(Path.GetTempPath(), "KeyPeck-debug.log");
    private static readonly object Gate = new();
    private static readonly BoundedLogQueue Queue = new(Capacity);

    private static Thread? _writer;
    private static bool _writing;
    private static bool _waiting;
    private static bool _stopped;

    public static bool Enabled
    {
        get => _enabled;
        private set => _enabled = value;
    }

    public static void SetEnabled(bool settingsEnabled)
    {
        Enabled = EnvEnabled || settingsEnabled;
    }

    public static void WriteFailure(string operation, Exception exception)
    {
        if (!Enabled)
        {
            return;
        }

        Write($"{operation} failed type={exception.GetType().Name}");
    }

    public static void WriteFailure(string operation, int expected, int actual, int error)
    {
        if (!Enabled)
        {
            return;
        }

        Write($"{operation} failed expected={expected} actual={actual} error={error}");
    }

    public static void Write(string message)
    {
        if (!Enabled)
        {
            return;
        }

        var line = $"{DateTime.Now:HH:mm:ss.fff} {message}";
        lock (Gate)
        {
            if (_stopped)
            {
                return;
            }

            if (_writer == null)
            {
                _writer = new Thread(WriterMain)
                {
                    IsBackground = true,
                    Name = "KeyPeck DebugLog",
                };
                _writer.Start();
            }

            Queue.Enqueue(line);
            if (_waiting)
            {
                // Flush also waits on Gate; wake everyone so a waiter can't swallow the writer's wakeup.
                Monitor.PulseAll(Gate);
            }
        }
    }

    public static void Flush(int timeoutMs)
    {
        var deadline = Environment.TickCount64 + Math.Max(0, timeoutMs);
        lock (Gate)
        {
            while (Queue.Count > 0 || _writing)
            {
                var remaining = deadline - Environment.TickCount64;
                if (remaining <= 0)
                {
                    return;
                }

                Monitor.Wait(Gate, (int)Math.Min(remaining, int.MaxValue));
            }
        }
    }

    public static void Shutdown()
    {
        Flush(2000);
        Thread? writer;
        lock (Gate)
        {
            _stopped = true;
            Monitor.PulseAll(Gate);
            writer = _writer;
            _writer = null;
        }

        if (writer != null && writer != Thread.CurrentThread)
        {
            writer.Join(500);
        }
    }

    private static void WriterMain()
    {
        FileStream? stream = null;
        var batch = new List<string>(BatchSize);
        try
        {
            while (true)
            {
                batch.Clear();
                lock (Gate)
                {
                    while (Queue.Count == 0 && !_stopped)
                    {
                        _waiting = true;
                        Monitor.Wait(Gate);
                        _waiting = false;
                    }

                    if (Queue.Count == 0)
                    {
                        return;
                    }

                    while (batch.Count < BatchSize && Queue.TryDequeue(out var line))
                    {
                        batch.Add(line);
                    }

                    _writing = true;
                }

                try
                {
                    stream ??= new FileStream(
                        LogPath,
                        FileMode.Append,
                        FileAccess.Write,
                        FileShare.ReadWrite | FileShare.Delete);
                    var builder = new StringBuilder();
                    foreach (var line in batch)
                    {
                        builder.Append(line).Append(Environment.NewLine);
                    }

                    var bytes = Encoding.UTF8.GetBytes(builder.ToString());
                    stream.Write(bytes, 0, bytes.Length);
                    stream.Flush();
                }
                catch
                {
                    try
                    {
                        stream?.Dispose();
                    }
                    catch
                    {
                    }

                    stream = null;
                }
                finally
                {
                    lock (Gate)
                    {
                        _writing = false;
                        Monitor.PulseAll(Gate);
                    }
                }
            }
        }
        finally
        {
            try
            {
                stream?.Dispose();
            }
            catch
            {
            }
        }
    }
}
