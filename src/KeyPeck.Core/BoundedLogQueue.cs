namespace KeyPeck.Core;

// Fixed-capacity FIFO for debug log lines; when full, the oldest line is dropped.
// Callers synchronize access (DebugLog uses a lock around the queue and writer state).
public sealed class BoundedLogQueue
{
    private readonly Queue<string> _items;
    private readonly int _capacity;

    public BoundedLogQueue(int capacity)
    {
        if (capacity <= 0)
        {
            throw new ArgumentOutOfRangeException(nameof(capacity));
        }

        _capacity = capacity;
        _items = new Queue<string>(capacity);
    }

    public int Count => _items.Count;

    public int DroppedCount { get; private set; }

    public void Enqueue(string item)
    {
        ArgumentNullException.ThrowIfNull(item);
        if (_items.Count == _capacity)
        {
            _items.Dequeue();
            DroppedCount++;
        }

        _items.Enqueue(item);
    }

    public bool TryDequeue(out string item)
    {
        if (_items.Count == 0)
        {
            item = string.Empty;
            return false;
        }

        item = _items.Dequeue();
        return true;
    }
}
