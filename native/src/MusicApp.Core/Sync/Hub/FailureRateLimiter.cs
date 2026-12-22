namespace MusicApp.Core.Sync.Hub;

/// <summary>
/// Counts failures per key (a client address) in a sliding window; used on pairing (FailureRateLimiter.kt).
/// Only failures count. Thread-safe.
/// </summary>
public sealed class FailureRateLimiter(int maxFailures = 10, long windowMs = 5 * 60 * 1000L, Func<long>? now = null)
{
    private const int SweepThreshold = 1_000;
    private readonly Func<long> _now = now ?? (() => DateTimeOffset.UtcNow.ToUnixTimeMilliseconds());
    private readonly Dictionary<string, Queue<long>> _failures = new(StringComparer.Ordinal);
    private readonly Lock _lock = new();

    public bool IsLimited(string key)
    {
        lock (_lock) return Recent(key) is { } q && q.Count >= maxFailures;
    }

    public void RecordFailure(string key)
    {
        lock (_lock)
        {
            if (_failures.Count >= SweepThreshold) foreach (var k in _failures.Keys.ToList()) Recent(k);
            if (!_failures.TryGetValue(key, out var q)) _failures[key] = q = new Queue<long>();
            q.Enqueue(_now());
        }
    }

    /// <summary>Seconds until the limit lifts: when the failure that made the count reach the maximum ages out.</summary>
    public long RetryAfterSeconds(string key)
    {
        lock (_lock)
        {
            if (Recent(key) is not { } q || q.Count < maxFailures) return 0;
            var deciding = q.ElementAt(q.Count - maxFailures);
            return Math.Max((deciding + windowMs - _now()) / 1000 + 1, 1);
        }
    }

    private Queue<long>? Recent(string key)
    {
        if (!_failures.TryGetValue(key, out var q)) return null;
        var cutoff = _now() - windowMs;
        while (q.Count > 0 && q.Peek() <= cutoff) q.Dequeue();
        if (q.Count > 0) return q;
        _failures.Remove(key);
        return null;
    }
}
