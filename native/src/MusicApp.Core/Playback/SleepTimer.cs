namespace MusicApp.Core.Playback;

public enum SleepTimerMode { Off, After, EndOfSong }

/// <summary>
/// Stops the music after a while (<see cref="Start"/>) or when the current song ends
/// (<see cref="StartEndOfSong"/>), fading out over the last <see cref="FadeDuration"/> through
/// <see cref="PlaybackController.FadeGain"/>, so the user's volume is never changed or saved. After it
/// has stopped, the fade is undone: the next Play is at the normal volume. Thread-safe.
/// </summary>
public sealed class SleepTimer : IDisposable
{
    public static readonly TimeSpan FadeDuration = TimeSpan.FromSeconds(10);

    /// <summary>How often the fade is updated.</summary>
    public static readonly TimeSpan TickInterval = TimeSpan.FromMilliseconds(250);

    private readonly PlaybackController _player;
    private readonly TimeProvider _time;
    private readonly Lock _gate = new();
    private SleepTimerMode _mode;
    private DateTimeOffset _deadline;
    private ITimer? _ticker;
    private bool _disposed;

    public SleepTimer(PlaybackController player, TimeProvider? time = null)
    {
        _player = player;
        _time = time ?? TimeProvider.System;
    }

    /// <summary>Started, stopped, or finished; for the UI (raised on any thread).</summary>
    public event EventHandler? Changed;

    public SleepTimerMode Mode { get { lock (_gate) return _mode; } }

    /// <summary>Time left: until the deadline, or until the current song ends; null when off.</summary>
    public TimeSpan? Remaining
    {
        get
        {
            lock (_gate)
            {
                return _mode switch
                {
                    SleepTimerMode.After => Max0(_deadline - _time.GetUtcNow()),
                    SleepTimerMode.EndOfSong => SongLeft(),
                    _ => null,
                };
            }
        }
    }

    /// <summary>Stops the music <paramref name="duration"/> from now. Replaces any running timer.</summary>
    public void Start(TimeSpan duration)
    {
        ArgumentOutOfRangeException.ThrowIfLessThanOrEqual(duration, TimeSpan.Zero);
        lock (_gate)
        {
            if (_disposed) return;
            _mode = SleepTimerMode.After;
            _deadline = _time.GetUtcNow() + duration;
            StartTicking();
        }
        _player.StopAfterCurrent = false;
        _player.FadeGain = 1;
        Changed?.Invoke(this, EventArgs.Empty);
    }

    /// <summary>Stops the music when the current song ends (the next one is left ready, paused).</summary>
    public void StartEndOfSong()
    {
        lock (_gate)
        {
            if (_disposed) return;
            _mode = SleepTimerMode.EndOfSong;
            StartTicking();
        }
        _player.FadeGain = 1;
        _player.StopAfterCurrent = true;
        Changed?.Invoke(this, EventArgs.Empty);
    }

    public void Cancel()
    {
        if (!TurnOff()) return;
        _player.StopAfterCurrent = false;
        _player.FadeGain = 1;
        Changed?.Invoke(this, EventArgs.Empty);
    }

    private void StartTicking()
    {
        _ticker ??= _time.CreateTimer(_ => Tick(), null, TickInterval, TickInterval);
    }

    /// <summary>True when it was on.</summary>
    private bool TurnOff()
    {
        lock (_gate)
        {
            _ticker?.Dispose();
            _ticker = null;
            if (_mode == SleepTimerMode.Off) return false;
            _mode = SleepTimerMode.Off;
            return true;
        }
    }

    private void Tick()
    {
        SleepTimerMode mode;
        DateTimeOffset deadline;
        lock (_gate)
        {
            if (_disposed) return;
            mode = _mode;
            deadline = _deadline;
        }
        switch (mode)
        {
            case SleepTimerMode.After:
                var left = deadline - _time.GetUtcNow();
                if (left <= TimeSpan.Zero)
                {
                    _player.Pause();
                    Finish();
                }
                else
                {
                    _player.FadeGain = Fade(left);
                }
                break;
            case SleepTimerMode.EndOfSong:
                if (!_player.StopAfterCurrent)
                {
                    Finish(); // the song ended and the player stopped (or the user turned it off there)
                    break;
                }
                var now = _player.Current;
                _player.FadeGain = now is { IsPlaying: true } && now.Duration > TimeSpan.Zero ? Fade(now.Duration - now.Position) : 1;
                break;
        }
    }

    private void Finish()
    {
        if (!TurnOff()) return;
        _player.FadeGain = 1;
        Changed?.Invoke(this, EventArgs.Empty);
    }

    private static double Fade(TimeSpan left) => left >= FadeDuration ? 1 : Math.Clamp(left / FadeDuration, 0, 1);

    private TimeSpan? SongLeft()
    {
        var now = _player.Current;
        if (now is null || now.Duration <= TimeSpan.Zero) return null;
        return Max0(now.Duration - now.Position);
    }

    private static TimeSpan Max0(TimeSpan t) => t < TimeSpan.Zero ? TimeSpan.Zero : t;

    public void Dispose()
    {
        lock (_gate)
        {
            if (_disposed) return;
            _disposed = true;
            _ticker?.Dispose();
            _ticker = null;
        }
    }
}
