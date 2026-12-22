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
    /// <summary>Changes with every Start, Cancel and finish: a tick that read an older one does nothing.</summary>
    private int _generation;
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
            _generation++;
            _mode = SleepTimerMode.After;
            _deadline = _time.GetUtcNow() + duration;
            StartTicking();
            _player.StopAfterCurrent = false;
            _player.FadeGain = 1;
        }
        Changed?.Invoke(this, EventArgs.Empty);
    }

    /// <summary>Stops the music when the current song ends (the next one is left ready, paused).</summary>
    public void StartEndOfSong()
    {
        lock (_gate)
        {
            if (_disposed) return;
            _generation++;
            _mode = SleepTimerMode.EndOfSong;
            StartTicking();
            _player.FadeGain = 1;
            _player.StopAfterCurrent = true; // under the lock: a tick must not see the mode without it
        }
        Changed?.Invoke(this, EventArgs.Empty);
    }

    public void Cancel()
    {
        lock (_gate)
        {
            if (!TurnOff(null)) return;
            _player.StopAfterCurrent = false;
            _player.FadeGain = 1;
        }
        Changed?.Invoke(this, EventArgs.Empty);
    }

    private void StartTicking()
    {
        _ticker ??= _time.CreateTimer(_ => Tick(), null, TickInterval, TickInterval);
    }

    /// <summary>
    /// Turns the timer off; true when it was on. With <paramref name="generation"/>, only if no Start or Cancel
    /// came since that tick read the state (then the newer call decides). Call under the lock.
    /// </summary>
    private bool TurnOff(int? generation)
    {
        if (generation is { } g && g != _generation) return false;
        _ticker?.Dispose();
        _ticker = null;
        if (_mode == SleepTimerMode.Off) return false;
        _mode = SleepTimerMode.Off;
        _generation++;
        return true;
    }

    /// <remarks>
    /// The state is read, then the player is looked at (the clock, the song's place) outside the lock; anything
    /// the tick then changes is done under the lock and only if <see cref="_generation"/> is still the one it read,
    /// so a Cancel or Start meanwhile is never undone by a stale fade or pause.
    /// </remarks>
    private void Tick()
    {
        SleepTimerMode mode;
        DateTimeOffset deadline;
        int generation;
        lock (_gate)
        {
            if (_disposed) return;
            mode = _mode;
            deadline = _deadline;
            generation = _generation;
        }
        switch (mode)
        {
            case SleepTimerMode.After:
                var left = deadline - _time.GetUtcNow();
                if (left <= TimeSpan.Zero)
                {
                    lock (_gate)
                    {
                        if (_disposed || !TurnOff(generation)) return;
                    }
                    _player.Pause();
                    _player.FadeGain = 1; // the next Play is at the normal volume
                    Changed?.Invoke(this, EventArgs.Empty);
                }
                else
                {
                    SetFade(generation, Fade(left));
                }
                break;
            case SleepTimerMode.EndOfSong:
                if (!_player.StopAfterCurrent)
                {
                    Finish(generation); // the song ended and the player stopped (or the user turned it off there)
                    break;
                }
                // Paused or playing: a pause in the last seconds keeps the fade, so Play doesn't blip at full volume.
                var now = _player.Current;
                SetFade(generation, now is { Duration.Ticks: > 0 } ? Fade(now.Duration - now.Position) : 1);
                break;
        }
    }

    private void SetFade(int generation, double fade)
    {
        lock (_gate)
        {
            if (_disposed || generation != _generation) return;
            _player.FadeGain = fade;
        }
    }

    private void Finish(int generation)
    {
        lock (_gate)
        {
            if (_disposed || !TurnOff(generation)) return;
            _player.FadeGain = 1;
        }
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
