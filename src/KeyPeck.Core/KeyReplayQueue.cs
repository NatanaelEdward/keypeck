namespace KeyPeck.Core;

public readonly record struct KeyReplayBatch(
    long Foreground,
    long Generation,
    int FirstKey,
    int SecondKey,
    int KeyCount)
{
    public bool HasSecond => KeyCount > 1;
}

// Single-producer/single-consumer bounded ring used to hand replayed key batches from the
// hook thread to the replay worker without locks or unbounded growth.
public sealed class KeyReplayQueue
{
    private readonly KeyReplayBatch[] _buffer;
    private readonly int _capacity;
    private long _head;
    private long _tail;

    public KeyReplayQueue(int capacity = 256)
    {
        if (capacity <= 0)
        {
            throw new ArgumentOutOfRangeException(nameof(capacity));
        }

        _buffer = new KeyReplayBatch[capacity];
        _capacity = capacity;
    }

    public int Count => (int)(Volatile.Read(ref _head) - Volatile.Read(ref _tail));

    public bool TryEnqueue(IReadOnlyList<int> keys, long foreground, long generation)
    {
        ArgumentNullException.ThrowIfNull(keys);
        if (keys.Count == 0)
        {
            return true;
        }

        if (keys.Count > 2)
        {
            return false;
        }

        var head = Volatile.Read(ref _head);
        var tail = Volatile.Read(ref _tail);
        if (head - tail >= _capacity)
        {
            return false;
        }

        _buffer[(int)(head % _capacity)] = new KeyReplayBatch(
            foreground,
            generation,
            keys[0],
            keys.Count > 1 ? keys[1] : 0,
            keys.Count);
        Volatile.Write(ref _head, head + 1);
        return true;
    }

    public bool TryDequeue(long currentGeneration, out KeyReplayBatch batch)
    {
        while (true)
        {
            var tail = Volatile.Read(ref _tail);
            var head = Volatile.Read(ref _head);
            if (tail == head)
            {
                batch = default;
                return false;
            }

            var item = _buffer[(int)(tail % _capacity)];
            Volatile.Write(ref _tail, tail + 1);
            if (item.Generation != currentGeneration)
            {
                continue;
            }

            batch = item;
            return true;
        }
    }
}
