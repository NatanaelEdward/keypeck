using KeyPeck.Core;

namespace KeyPeck.Core.Tests;

public class KeyReplayQueueTests
{
    private static KeyReplayBatch[] Drain(KeyReplayQueue queue, long generation)
    {
        var batches = new List<KeyReplayBatch>();
        while (queue.TryDequeue(generation, out var batch))
        {
            batches.Add(batch);
        }

        return batches.ToArray();
    }

    [Fact]
    public void EnqueueAndDequeue_PreserveFifoOrderAcrossBatches()
    {
        var queue = new KeyReplayQueue();

        Assert.True(queue.TryEnqueue(new[] { 1, 2 }, 0x1111, 7));
        Assert.True(queue.TryEnqueue(new[] { 3 }, 0x2222, 7));
        Assert.Equal(2, queue.Count);

        var batches = Drain(queue, 7);
        Assert.Equal(2, batches.Length);
        Assert.Equal(new KeyReplayBatch(0x1111, 7, 1, 2, 2), batches[0]);
        Assert.Equal(new KeyReplayBatch(0x2222, 7, 3, 0, 1), batches[1]);
        Assert.Equal(0, queue.Count);
        Assert.False(queue.TryDequeue(7, out _));
    }

    [Fact]
    public void Ring_WrapsWithoutReorderingOrOverwriting()
    {
        var queue = new KeyReplayQueue(2);

        Assert.True(queue.TryEnqueue(new[] { 1, 2 }, 1, 1));
        Assert.True(queue.TryEnqueue(new[] { 3 }, 1, 1));
        Assert.True(queue.TryDequeue(1, out var first));
        Assert.Equal(new KeyReplayBatch(1, 1, 1, 2, 2), first);

        Assert.True(queue.TryEnqueue(new[] { 4, 5 }, 1, 1));
        Assert.True(queue.TryDequeue(1, out var second));
        Assert.Equal(new KeyReplayBatch(1, 1, 3, 0, 1), second);
        Assert.True(queue.TryEnqueue(new[] { 6 }, 1, 1));
        Assert.Equal(
            new[]
            {
                new KeyReplayBatch(1, 1, 4, 5, 2),
                new KeyReplayBatch(1, 1, 6, 0, 1),
            },
            Drain(queue, 1));
    }

    [Fact]
    public void Overflow_RejectsWholeBatchAndKeepsExistingBatches()
    {
        var queue = new KeyReplayQueue(2);
        Assert.True(queue.TryEnqueue(new[] { 1, 2 }, 1, 1));
        Assert.True(queue.TryEnqueue(new[] { 3 }, 1, 1));

        Assert.False(queue.TryEnqueue(new[] { 4, 5 }, 1, 1));
        Assert.Equal(2, queue.Count);
        Assert.Equal(
            new[]
            {
                new KeyReplayBatch(1, 1, 1, 2, 2),
                new KeyReplayBatch(1, 1, 3, 0, 1),
            },
            Drain(queue, 1));

        Assert.True(queue.TryEnqueue(new[] { 4, 5 }, 1, 1));
        Assert.Equal(new[] { new KeyReplayBatch(1, 1, 4, 5, 2) }, Drain(queue, 1));
    }

    [Fact]
    public void StaleBatches_AreDiscardedDuringDequeue()
    {
        var queue = new KeyReplayQueue(4);
        Assert.True(queue.TryEnqueue(new[] { 1 }, 1, 1));
        Assert.True(queue.TryEnqueue(new[] { 2, 3 }, 2, 2));
        Assert.True(queue.TryEnqueue(new[] { 4 }, 1, 1));
        Assert.True(queue.TryEnqueue(new[] { 5 }, 3, 2));

        Assert.Equal(
            new[]
            {
                new KeyReplayBatch(2, 2, 2, 3, 2),
                new KeyReplayBatch(3, 2, 5, 0, 1),
            },
            Drain(queue, 2));
        Assert.Equal(0, queue.Count);
    }

    [Fact]
    public void EmptyEnqueue_IsAcceptedAndAddsNothing()
    {
        var queue = new KeyReplayQueue();

        Assert.True(queue.TryEnqueue(Array.Empty<int>(), 1, 1));
        Assert.Equal(0, queue.Count);
        Assert.False(queue.TryDequeue(1, out _));
    }

    [Fact]
    public void OversizedBatch_IsRejectedWithoutPartialKeys()
    {
        var queue = new KeyReplayQueue();

        Assert.False(queue.TryEnqueue(new[] { 1, 2, 3 }, 1, 1));
        Assert.Equal(0, queue.Count);
        Assert.False(queue.TryDequeue(1, out _));
    }

    [Fact]
    public void InvalidCapacityOrNullKeys_Throws()
    {
        Assert.Throws<ArgumentOutOfRangeException>(() => new KeyReplayQueue(0));
        Assert.Throws<ArgumentOutOfRangeException>(() => new KeyReplayQueue(-1));

        var queue = new KeyReplayQueue();
        Assert.Throws<ArgumentNullException>(() => queue.TryEnqueue(null!, 1, 1));
    }
}
