namespace KeyPeck.Core;

public sealed class WindowQuarantine
{
    private readonly long _ttlMs;
    private readonly object _lock = new();
    private readonly Dictionary<long, long> _expiresAt = new();

    public WindowQuarantine(long ttlMs = 120000)
    {
        if (ttlMs <= 0)
        {
            throw new ArgumentOutOfRangeException(nameof(ttlMs));
        }

        _ttlMs = ttlMs;
    }

    public bool IsQuarantined(long hwnd, long nowMs)
    {
        lock (_lock)
        {
            return _expiresAt.TryGetValue(hwnd, out var expiresAt) && nowMs < expiresAt;
        }
    }

    public void Quarantine(long hwnd, long nowMs)
    {
        lock (_lock)
        {
            _expiresAt[hwnd] = nowMs + _ttlMs;
        }
    }

    public void Prune(long nowMs)
    {
        lock (_lock)
        {
            List<long>? expired = null;
            foreach (var pair in _expiresAt)
            {
                if (nowMs >= pair.Value)
                {
                    (expired ??= new List<long>()).Add(pair.Key);
                }
            }

            if (expired == null)
            {
                return;
            }

            foreach (var hwnd in expired)
            {
                _expiresAt.Remove(hwnd);
            }
        }
    }
}
