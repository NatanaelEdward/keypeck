namespace KeyPeck.Core;

public enum HintPhase
{
    Idle,
    Scanning,
    Hints,
    Grid,
    Nudge,
}

public sealed class HintSessionState
{
    private int _generation;
    private volatile HintPhase _phase = HintPhase.Idle;

    public HintPhase Phase => _phase;

    public int Generation => Volatile.Read(ref _generation);

    public bool IsActive => _phase != HintPhase.Idle;

    public int TryStart()
    {
        if (_phase != HintPhase.Idle)
        {
            return 0;
        }

        var generation = Interlocked.Increment(ref _generation);
        _phase = HintPhase.Scanning;
        return generation;
    }

    public void SetPhase(int generation, HintPhase phase)
    {
        if (generation != Volatile.Read(ref _generation))
        {
            return;
        }

        _phase = phase;
    }

    public bool IsCurrent(int generation, HintPhase phase) =>
        generation == Volatile.Read(ref _generation) && _phase == phase;

    public bool CanShowScanResult(int generation, long foregroundId, long expectedForegroundId) =>
        generation == Volatile.Read(ref _generation)
        && _phase == HintPhase.Scanning
        && expectedForegroundId != 0
        && foregroundId == expectedForegroundId;

    public int Cancel()
    {
        _phase = HintPhase.Idle;
        return Interlocked.Increment(ref _generation);
    }
}
