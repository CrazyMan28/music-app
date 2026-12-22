namespace MusicApp.Linux.Ui;

/// <summary>
/// The seek slider's rule, kept free of GTK so it can be tested. While the user moves the slider nothing
/// seeks (every GTK change-value would be an accurate, flushing seek) and the position ticker leaves the
/// slider alone; once it has been still for <see cref="QuietTime"/>, the player seeks to where it is.
/// </summary>
/// <param name="seek">Called on a timer thread; the player is thread-safe.</param>
public sealed class SeekScrubber(Action<TimeSpan> seek, TimeProvider? time = null) : IDisposable
{
    /// <summary>How long the slider must be still before it seeks.</summary>
    public static readonly TimeSpan QuietTime = TimeSpan.FromMilliseconds(200);

    private readonly Lock _gate = new();
    private readonly TimeProvider _time = time ?? TimeProvider.System;
    private ITimer? _timer;
    private double _target;
    private bool _scrubbing;

    /// <summary>The user is moving the slider: the position ticker must not move it under them.</summary>
    public bool IsScrubbing { get { lock (_gate) return _scrubbing; } }

    /// <summary>The user moved the slider to <paramref name="seconds"/>.</summary>
    public void Moved(double seconds)
    {
        lock (_gate)
        {
            _target = Math.Max(0, seconds);
            _scrubbing = true;
            _timer ??= _time.CreateTimer(_ => Settle(), null, Timeout.InfiniteTimeSpan, Timeout.InfiniteTimeSpan);
            _timer.Change(QuietTime, Timeout.InfiniteTimeSpan);
        }
    }

    private void Settle()
    {
        double target;
        lock (_gate)
        {
            if (!_scrubbing) return;
            target = _target;
        }
        seek(TimeSpan.FromSeconds(target));
        lock (_gate) _scrubbing = false; // after the seek, so the ticker never shows the old position
    }

    public void Dispose()
    {
        lock (_gate)
        {
            _timer?.Dispose();
            _timer = null;
            _scrubbing = false;
        }
    }
}
