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
    private int _phase = (int)HintPhase.Idle;

    public HintPhase Phase => (HintPhase)Volatile.Read(ref _phase);

    public int Generation => Volatile.Read(ref _generation);

    public bool IsActive => Phase != HintPhase.Idle;

    public int TryStart()
    {
        if (Interlocked.CompareExchange(ref _phase, (int)HintPhase.Scanning, (int)HintPhase.Idle) != (int)HintPhase.Idle)
        {
            return 0;
        }

        return Interlocked.Increment(ref _generation);
    }

    public void SetPhase(int generation, HintPhase phase)
    {
        if (generation <= 0 || generation != Volatile.Read(ref _generation))
        {
            return;
        }

        Volatile.Write(ref _phase, (int)phase);
    }

    public bool IsCurrent(int generation, HintPhase phase) =>
        generation > 0 && generation == Volatile.Read(ref _generation) && Phase == phase;

    public bool CanShowScanResult(int generation, long foregroundId, long expectedForegroundId) =>
        generation > 0
        && generation == Volatile.Read(ref _generation)
        && Phase == HintPhase.Scanning
        && expectedForegroundId != 0
        && foregroundId == expectedForegroundId;

    public int Cancel()
    {
        Volatile.Write(ref _phase, (int)HintPhase.Idle);
        return Interlocked.Increment(ref _generation);
    }
}
