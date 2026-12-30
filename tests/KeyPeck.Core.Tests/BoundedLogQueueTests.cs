using KeyPeck.Core;

namespace KeyPeck.Core.Tests;

public class BoundedLogQueueTests
{
    [Fact]
    public void EnqueueAndDequeue_PreserveFifoOrder()
    {
        var queue = new BoundedLogQueue(3);

        queue.Enqueue("a");
        queue.Enqueue("b");

        Assert.Equal(2, queue.Count);
        Assert.True(queue.TryDequeue(out var first));
        Assert.Equal("a", first);
        Assert.True(queue.TryDequeue(out var second));
        Assert.Equal("b", second);
        Assert.False(queue.TryDequeue(out _));
        Assert.Equal(0, queue.Count);
    }

    [Fact]
    public void EnqueueAtCapacity_DropsOldestEntry()
    {
        var queue = new BoundedLogQueue(3);

        queue.Enqueue("a");
        queue.Enqueue("b");
        queue.Enqueue("c");
        queue.Enqueue("d");

        Assert.Equal(3, queue.Count);
        Assert.Equal(1, queue.DroppedCount);
        Assert.True(queue.TryDequeue(out var first));
        Assert.Equal("b", first);
        Assert.True(queue.TryDequeue(out var second));
        Assert.Equal("c", second);
        Assert.True(queue.TryDequeue(out var third));
        Assert.Equal("d", third);
    }

    [Theory]
    [InlineData(0)]
    [InlineData(-1)]
    public void Constructor_RejectsNonPositiveCapacity(int capacity)
    {
        Assert.Throws<ArgumentOutOfRangeException>(() => new BoundedLogQueue(capacity));
    }

    [Fact]
    public void Enqueue_RejectsNullEntry()
    {
        var queue = new BoundedLogQueue(2);

        Assert.Throws<ArgumentNullException>(() => queue.Enqueue(null!));
    }
}
