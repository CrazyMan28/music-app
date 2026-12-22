namespace MusicApp.Core.Sync;

/// <summary>
/// Orders two versions of the same record: the later <see cref="ModifiedAt"/> wins, and when two
/// devices stamp the same millisecond the <see cref="DeviceId"/> breaks the tie (ordinal UTF-16, as
/// Kotlin's String.compareTo), so every device and the hub pick the same winner.
/// </summary>
public readonly record struct RecordVersion(long ModifiedAt, string DeviceId) : IComparable<RecordVersion>
{
    public int CompareTo(RecordVersion other)
    {
        var byTime = ModifiedAt.CompareTo(other.ModifiedAt);
        return byTime != 0 ? byTime : string.CompareOrdinal(DeviceId, other.DeviceId);
    }

    /// <summary>True when this version should replace <paramref name="current"/> (which may not exist yet).</summary>
    public bool IsNewerThan(RecordVersion? current) => current is not { } c || CompareTo(c) > 0;

    public static bool operator <(RecordVersion a, RecordVersion b) => a.CompareTo(b) < 0;
    public static bool operator >(RecordVersion a, RecordVersion b) => a.CompareTo(b) > 0;
    public static bool operator <=(RecordVersion a, RecordVersion b) => a.CompareTo(b) <= 0;
    public static bool operator >=(RecordVersion a, RecordVersion b) => a.CompareTo(b) >= 0;

    /// <summary>A device clock far in the future would win every later conflict; the hub caps what it accepts.</summary>
    public static long ClampModifiedAt(long modifiedAt, long nowMs, long maxFutureMs = SyncProtocol.MaxFutureSkewMs) =>
        Math.Max(Math.Min(modifiedAt, nowMs + maxFutureMs), 0L);
}

/// <summary>
/// Stamps local edits: every stamp is at least one past the newest stamp ever observed, so an edit
/// made right after seeing a record from a clock ahead of ours still wins, and stamps keep
/// increasing if the wall clock jumps back. Thread-safe.
/// </summary>
public sealed class RecordClock(Func<long> wallClock, long initialFloor = 0)
{
    private readonly Lock _lock = new();
    private long _floor = initialFloor;

    public long Next()
    {
        lock (_lock)
        {
            var stamp = Math.Max(wallClock(), _floor + 1);
            _floor = stamp;
            return stamp;
        }
    }

    /// <summary>Call with the modifiedAt of every remote record seen.</summary>
    public void Observe(long remoteModifiedAt)
    {
        lock (_lock)
        {
            if (remoteModifiedAt > _floor) _floor = remoteModifiedAt;
        }
    }

    public long Floor
    {
        get { lock (_lock) return _floor; }
    }
}
