namespace KeyPeck.Core;

// Single-producer/single-consumer bounded ring used to hand replayed keys from the
// hook thread to the replay worker without locks or unbounded growth.
public sealed class KeyReplayQueue
{
    private readonly int[] _buffer;
    private readonly int _capacity;
    private long _head;
    private long _tail;

    public KeyReplayQueue(int capacity = 256)
    {
        if (capacity <= 0)
        {
            throw new ArgumentOutOfRangeException(nameof(capacity));
        }

        _buffer = new int[capacity];
        _capacity = capacity;
    }

    public int Count => (int)(Volatile.Read(ref _head) - Volatile.Read(ref _tail));

    public bool TryEnqueue(IReadOnlyList<int> keys)
    {
        ArgumentNullException.ThrowIfNull(keys);
        var head = Volatile.Read(ref _head);
        var tail = Volatile.Read(ref _tail);
        if (keys.Count > _capacity - (head - tail))
        {
            return false;
        }

        for (var i = 0; i < keys.Count; i++)
        {
            _buffer[(int)((head + i) % _capacity)] = keys[i];
        }

        Volatile.Write(ref _head, head + keys.Count);
        return true;
    }

    public bool TryDequeue(out int key)
    {
        var tail = Volatile.Read(ref _tail);
        var head = Volatile.Read(ref _head);
        if (tail == head)
        {
            key = 0;
            return false;
        }

        key = _buffer[(int)(tail % _capacity)];
        Volatile.Write(ref _tail, tail + 1);
        return true;
    }
}
