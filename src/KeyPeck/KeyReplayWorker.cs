using KeyPeck.Core;
using KeyPeck.Native;

namespace KeyPeck;

// Sends replayed key batches from a dedicated thread so the low-level hook never calls SendInput.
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

    public Func<long>? CurrentGeneration { get; set; }

    public Func<KeyReplayBatch, bool>? CanSend { get; set; }

    // Single producer: the hook thread. Fixed ring avoids locks and collection growth in the callback.
    public void Enqueue(IReadOnlyList<int> keys, IntPtr foreground, long generation)
    {
        if (keys == null || keys.Count == 0 || Volatile.Read(ref _disposed) != 0)
        {
            return;
        }

        // shortcut: fixed 256-batch replay ring drops on overflow, upgrade if replays ever exceed it
        if (!_queue.TryEnqueue(keys, foreground.ToInt64(), generation))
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
            var generation = CurrentGeneration?.Invoke() ?? 0;
            if (_queue.TryDequeue(generation, out var batch))
            {
                if (CanSend?.Invoke(batch) == false)
                {
                    continue;
                }

                try
                {
                    // One SendInput call for the whole ordered batch; never retry a partial delivery.
                    NativeMethods.ReplayKeys((ushort)batch.FirstKey, (ushort)batch.SecondKey, batch.HasSecond);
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
