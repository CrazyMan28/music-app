namespace MusicApp.Core.Playback;

/// <summary>
/// A seek that an engine can't do yet, held until it can. Windows' <c>MediaPlayer</c> ignores a seek until
/// the file is open (MediaOpened), and "Resume where you left off" seeks straight after Open: the output
/// holds the place here, reports it as the position meanwhile, and applies it once the file is seekable.
/// </summary>
/// <remarks>Thread-safe.</remarks>
public sealed class PendingSeek
{
    private readonly Lock _gate = new();
    private TimeSpan? _pending;

    /// <summary>A seek to <paramref name="position"/>. True: do it now; false: it is held until <see cref="TakeWhenSeekable"/>.</summary>
    public bool Request(TimeSpan position, bool canSeek)
    {
        lock (_gate)
        {
            if (canSeek)
            {
                _pending = null;
                return true;
            }
            _pending = position < TimeSpan.Zero ? TimeSpan.Zero : position;
            return false;
        }
    }

    /// <summary>The position to report: the held seek while there is one, else the engine's.</summary>
    public TimeSpan Position(TimeSpan engine)
    {
        lock (_gate) return _pending ?? engine;
    }

    /// <summary>When the engine can seek now, the held seek to do (once); null when there is none or it still can't.</summary>
    public TimeSpan? TakeWhenSeekable(bool canSeek)
    {
        lock (_gate)
        {
            if (!canSeek) return null;
            var pending = _pending;
            _pending = null;
            return pending;
        }
    }

    /// <summary>Another file was opened: the held seek was about the previous one.</summary>
    public void Reset()
    {
        lock (_gate) _pending = null;
    }
}
