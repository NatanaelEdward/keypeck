namespace KeyPeck.Core;

public readonly record struct ProcessNameCacheEntry(string Name, long? StartTicks, long CachedAt);

public static class ProcessNameCachePolicy
{
    public const long FallbackTtlMs = 30000;

    // Match process start time when both sides have it so PID reuse is caught; otherwise use a short TTL.
    public static bool IsHit(ProcessNameCacheEntry entry, long? currentStartTicks, long now) =>
        entry.StartTicks.HasValue && currentStartTicks.HasValue
            ? entry.StartTicks.Value == currentStartTicks.Value
            : now - entry.CachedAt < FallbackTtlMs;
}
