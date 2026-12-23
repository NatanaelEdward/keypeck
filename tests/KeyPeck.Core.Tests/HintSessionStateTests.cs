using KeyPeck.Core;

namespace KeyPeck.Core.Tests;

public class HintSessionStateTests
{
    private const long Fg = 0x1111;
    private const long OtherFg = 0x2222;

    [Fact]
    public void NewState_IsIdleAndInactive()
    {
        var state = new HintSessionState();

        Assert.Equal(HintPhase.Idle, state.Phase);
        Assert.Equal(0, state.Generation);
        Assert.False(state.IsActive);
    }

    [Fact]
    public void TryStart_ReturnsNewGenerationThenZeroWhileActive()
    {
        var state = new HintSessionState();

        var generation = state.TryStart();

        Assert.True(generation > 0);
        Assert.Equal(generation, state.Generation);
        Assert.Equal(HintPhase.Scanning, state.Phase);
        Assert.True(state.IsActive);

        Assert.Equal(0, state.TryStart());
        Assert.Equal(generation, state.Generation);
        Assert.Equal(HintPhase.Scanning, state.Phase);

        state.SetPhase(generation, HintPhase.Hints);
        Assert.Equal(0, state.TryStart());
        Assert.Equal(generation, state.Generation);
        Assert.Equal(HintPhase.Hints, state.Phase);
    }

    [Fact]
    public void Cancel_ClearsActiveAndAdvancesGeneration()
    {
        var state = new HintSessionState();
        var generation = state.TryStart();

        var cancelled = state.Cancel();

        Assert.True(cancelled > generation);
        Assert.Equal(cancelled, state.Generation);
        Assert.Equal(HintPhase.Idle, state.Phase);
        Assert.False(state.IsActive);
    }

    [Fact]
    public void Cancel_IgnoresStaleSetPhaseAndIsCurrent()
    {
        var state = new HintSessionState();
        var generation = state.TryStart();
        state.SetPhase(generation, HintPhase.Hints);

        state.Cancel();
        state.SetPhase(generation, HintPhase.Nudge);
        state.SetPhase(generation, HintPhase.Hints);

        Assert.Equal(HintPhase.Idle, state.Phase);
        Assert.False(state.IsActive);
        Assert.False(state.IsCurrent(generation, HintPhase.Hints));
        Assert.False(state.IsCurrent(generation, HintPhase.Idle));
    }

    [Fact]
    public void Cancel_OnIdleStillAdvancesGeneration()
    {
        var state = new HintSessionState();

        var first = state.Cancel();
        var second = state.Cancel();

        Assert.NotEqual(first, second);
        Assert.Equal(second, state.Generation);
        Assert.True(second > first);
        Assert.Equal(HintPhase.Idle, state.Phase);
        Assert.False(state.IsActive);
    }

    [Fact]
    public void TryStart_AfterCancelStartsNewGeneration()
    {
        var state = new HintSessionState();
        var first = state.TryStart();
        var cancelled = state.Cancel();

        var second = state.TryStart();

        Assert.True(second > 0);
        Assert.NotEqual(first, second);
        Assert.NotEqual(cancelled, second);
        Assert.Equal(second, state.Generation);
        Assert.Equal(HintPhase.Scanning, state.Phase);
        Assert.True(state.IsActive);
    }

    [Fact]
    public void SetPhase_TransitionsOnlyWithMatchingGeneration()
    {
        var state = new HintSessionState();
        var generation = state.TryStart();

        state.SetPhase(generation, HintPhase.Hints);
        Assert.Equal(HintPhase.Hints, state.Phase);
        Assert.True(state.IsCurrent(generation, HintPhase.Hints));
        Assert.False(state.IsCurrent(generation, HintPhase.Scanning));
        Assert.False(state.IsCurrent(generation + 1, HintPhase.Hints));

        state.SetPhase(generation + 1, HintPhase.Grid);
        Assert.Equal(HintPhase.Hints, state.Phase);

        state.SetPhase(generation, HintPhase.Grid);
        Assert.Equal(HintPhase.Grid, state.Phase);
        Assert.True(state.IsCurrent(generation, HintPhase.Grid));

        state.SetPhase(generation, HintPhase.Nudge);
        Assert.Equal(HintPhase.Nudge, state.Phase);
        Assert.True(state.IsCurrent(generation, HintPhase.Nudge));
        Assert.False(state.IsCurrent(generation, HintPhase.Grid));
    }

    [Fact]
    public void CanShowScanResult_RequiresCurrentGenerationScanningPhaseAndSameForeground()
    {
        var state = new HintSessionState();
        var generation = state.TryStart();

        Assert.True(state.CanShowScanResult(generation, Fg, Fg));
        Assert.False(state.CanShowScanResult(generation, OtherFg, Fg));
        Assert.False(state.CanShowScanResult(generation, 0, Fg));
        Assert.False(state.CanShowScanResult(generation, 0, 0));
        Assert.False(state.CanShowScanResult(generation + 1, Fg, Fg));

        state.SetPhase(generation, HintPhase.Hints);
        Assert.False(state.CanShowScanResult(generation, Fg, Fg));

        var next = state.Cancel();
        Assert.False(state.CanShowScanResult(generation, Fg, Fg));
        var nextGeneration = state.TryStart();
        Assert.Equal(next + 1, nextGeneration);
        Assert.True(state.CanShowScanResult(nextGeneration, OtherFg, OtherFg));
    }

    [Fact]
    public void TryStart_ConcurrentCalls_OnlyOneSucceeds()
    {
        for (var iteration = 0; iteration < 20; iteration++)
        {
            var state = new HintSessionState();
            const int threadCount = 16;
            using var barrier = new Barrier(threadCount);
            var results = new int[threadCount];
            var threads = new Thread[threadCount];
            for (var i = 0; i < threadCount; i++)
            {
                var index = i;
                threads[i] = new Thread(() =>
                {
                    barrier.SignalAndWait();
                    results[index] = state.TryStart();
                });
                threads[i].Start();
            }

            foreach (var thread in threads)
            {
                thread.Join();
            }

            Assert.Equal(1, results.Count(result => result > 0));
            Assert.Equal(results.Max(), state.Generation);
            Assert.Equal(HintPhase.Scanning, state.Phase);
            Assert.True(state.IsActive);
        }
    }

    [Fact]
    public void SetPhase_AndIsCurrent_IgnoreNonPositiveGeneration()
    {
        var state = new HintSessionState();
        state.SetPhase(0, HintPhase.Hints);
        Assert.Equal(HintPhase.Idle, state.Phase);
        Assert.False(state.IsCurrent(0, HintPhase.Idle));
        Assert.False(state.IsCurrent(0, HintPhase.Hints));

        var generation = state.TryStart();
        state.SetPhase(0, HintPhase.Grid);
        state.SetPhase(-1, HintPhase.Grid);
        Assert.Equal(HintPhase.Scanning, state.Phase);
        Assert.False(state.IsCurrent(0, HintPhase.Scanning));
        Assert.False(state.IsCurrent(-1, HintPhase.Scanning));
        Assert.True(state.IsCurrent(generation, HintPhase.Scanning));
    }
}
