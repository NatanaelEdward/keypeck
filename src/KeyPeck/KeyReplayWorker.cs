using KeyPeck.Core;
using KeyPeck.Native;

namespace KeyPeck;

// Sends replayed keys from a dedicated thread so the low-level hook never calls SendInput.
internal sealed class KeyReplayWorker : IDisposable
{
    private readonly KeyReplayQueue _queue = new();
    private readonly AutoResetEvent _signal = new(false);
    private readonly Thread _thread;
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

    // Single producer: the hook thread. Fixed ring avoids locks and collection growth in the callback.
    public void Enqueue(IReadOnlyList<int> keys)
    {
        if (keys == null || keys.Count == 0 || Volatile.Read(ref _disposed) != 0)
        {
            return;
        }

        // shortcut: fixed 256-key replay ring drops on overflow, upgrade if replays ever exceed it
        if (!_queue.TryEnqueue(keys))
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
            if (_queue.TryDequeue(out var vk))
            {
                try
                {
                    NativeMethods.ReplayKey((ushort)vk);
                }
                catch
                {
                }

                continue;
            }

            try
            {
                _signal.WaitOne();
            }
            catch (ObjectDisposedException)
            {
                return;
            }
        }
    }
}
