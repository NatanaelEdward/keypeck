using KeyPeck.Core;

namespace KeyPeck.Core.Tests;

public class KeyReplayQueueTests
{
    private static int[] Drain(KeyReplayQueue queue)
    {
        var keys = new List<int>();
        while (queue.TryDequeue(out var key))
        {
            keys.Add(key);
        }

        return keys.ToArray();
    }

    [Fact]
    public void EnqueueAndDequeue_PreserveFifoOrderAcrossBatches()
    {
        var queue = new KeyReplayQueue();

        Assert.True(queue.TryEnqueue(new[] { 1, 2 }));
        Assert.True(queue.TryEnqueue(new[] { 3 }));
        Assert.Equal(3, queue.Count);

        Assert.Equal(new[] { 1, 2, 3 }, Drain(queue));
        Assert.Equal(0, queue.Count);
        Assert.False(queue.TryDequeue(out _));
    }

    [Fact]
    public void Ring_WrapsWithoutReorderingOrOverwriting()
    {
        var queue = new KeyReplayQueue(4);

        Assert.True(queue.TryEnqueue(new[] { 1, 2, 3 }));
        Assert.True(queue.TryDequeue(out var first));
        Assert.Equal(1, first);
        Assert.True(queue.TryDequeue(out var second));
        Assert.Equal(2, second);

        Assert.True(queue.TryEnqueue(new[] { 4, 5, 6 }));
        Assert.Equal(new[] { 3, 4, 5, 6 }, Drain(queue));
    }

    [Fact]
    public void Overflow_RejectsWholeBatchAndKeepsExistingKeys()
    {
        var queue = new KeyReplayQueue(4);
        Assert.True(queue.TryEnqueue(new[] { 1, 2, 3 }));

        Assert.False(queue.TryEnqueue(new[] { 4, 5 }));
        Assert.Equal(3, queue.Count);
        Assert.Equal(new[] { 1, 2, 3 }, Drain(queue));

        Assert.True(queue.TryEnqueue(new[] { 4, 5 }));
        Assert.Equal(new[] { 4, 5 }, Drain(queue));
    }

    [Fact]
    public void EmptyEnqueue_IsAcceptedAndAddsNothing()
    {
        var queue = new KeyReplayQueue();

        Assert.True(queue.TryEnqueue(Array.Empty<int>()));
        Assert.Equal(0, queue.Count);
        Assert.False(queue.TryDequeue(out _));
    }

    [Fact]
    public void InvalidCapacityOrNullKeys_Throws()
    {
        Assert.Throws<ArgumentOutOfRangeException>(() => new KeyReplayQueue(0));
        Assert.Throws<ArgumentOutOfRangeException>(() => new KeyReplayQueue(-1));

        var queue = new KeyReplayQueue();
        Assert.Throws<ArgumentNullException>(() => queue.TryEnqueue(null!));
    }
}
