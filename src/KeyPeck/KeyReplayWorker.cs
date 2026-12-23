using KeyPeck.Native;

namespace KeyPeck;

// Sends replayed keys from a dedicated thread so the low-level hook never calls SendInput.
internal sealed class KeyReplayWorker : IDisposable
{
    private const int Capacity = 256;
    private readonly int[] _buffer = new int[Capacity];
    private readonly AutoResetEvent _signal = new(false);
    private readonly Thread _thread;
    private long _head;
    private long _tail;
    private int _disposed;

    public KeyReplayWorker()
    {
        _thread = new Thread(Run)
        {
            IsBackground = true,
            Name = "KeyPeck KeyReplay",
        };
        _thread.Start();
    }

    // Single producer: the hook thread. The fixed ring keeps the hook callback allocation-free.
    public void Enqueue(IReadOnlyList<int> keys)
    {
        if (keys == null || keys.Count == 0 || Volatile.Read(ref _disposed) != 0)
        {
            return;
        }

        var head = Volatile.Read(ref _head);
        var tail = Volatile.Read(ref _tail);
        if (keys.Count > Capacity - (head - tail))
        {
            // shortcut: fixed 256-key replay ring drops on overflow, upgrade if replays ever exceed it
            return;
        }

        for (var i = 0; i < keys.Count; i++)
        {
            _buffer[(int)((head + i) % Capacity)] = keys[i];
        }

        Volatile.Write(ref _head, head + keys.Count);
        try
        {
            _signal.Set();
        }
        catch (ObjectDisposedException)
        {
        }
    }

    public void Dispose()
    {
        if (Interlocked.Exchange(ref _disposed, 1) != 0)
        {
            return;
        }

        try
        {
            _signal.Set();
        }
        catch (ObjectDisposedException)
        {
        }

        if (_thread.Join(500))
        {
            _signal.Dispose();
        }
    }

    private void Run()
    {
        while (Volatile.Read(ref _disposed) == 0)
        {
            var tail = Volatile.Read(ref _tail);
            var head = Volatile.Read(ref _head);
            if (tail == head)
            {
                try
                {
                    _signal.WaitOne();
                }
                catch (ObjectDisposedException)
                {
                    return;
                }

                continue;
            }

            var vk = _buffer[(int)(tail % Capacity)];
            Volatile.Write(ref _tail, tail + 1);
            try
            {
                NativeMethods.ReplayKey((ushort)vk);
            }
            catch
            {
            }
        }
    }
}
