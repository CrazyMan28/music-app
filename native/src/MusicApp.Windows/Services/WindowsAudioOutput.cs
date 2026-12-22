using MusicApp.Core.Playback;
using Windows.Media.Core;
using Windows.Media.Playback;

namespace MusicApp.WinUI.Services;

/// <summary>
/// <see cref="IAudioOutput"/> over Windows' own media engine (<see cref="Windows.Media.Playback.MediaPlayer"/>),
/// which plays the .m4a/.webm/.opus/.mp3 files the downloader saves with no extra codecs. Its automatic
/// media-key handling is switched off: <see cref="WindowsMediaControls"/> drives the system controls instead.
/// </summary>
/// <remarks>
/// Gapless: <see cref="Preload"/> creates and opens the next song's <see cref="MediaSource"/> while the current
/// one plays, so the <see cref="Open"/> that follows hands the player a source that is already parsed and
/// buffered, and the next song starts at once.
/// </remarks>
internal sealed class WindowsAudioOutput : IPreloadingAudioOutput
{
    private readonly MediaPlayer _player;
    private readonly Lock _gate = new();
    private bool _disposed;
    private long _source;
    private (string Path, MediaSource Source)? _preloaded;
    /// <summary>A seek before MediaOpened is ignored by MediaPlayer ("Resume where you left off" seeks right after Open): held until it can seek.</summary>
    private readonly PendingSeek _pendingSeek = new();

    public WindowsAudioOutput()
    {
        _player = new MediaPlayer
        {
            AutoPlay = false,
            AudioCategory = MediaPlayerAudioCategory.Media,
            IsLoopingEnabled = false,
        };
        // The playback controller owns next/previous/play/pause; SMTC buttons come through WindowsMediaControls.
        _player.CommandManager.IsEnabled = false;
        _player.MediaOpened += (_, _) => ApplyPendingSeek();
        _player.PlaybackSession.NaturalDurationChanged += (_, _) => ApplyPendingSeek();
        _player.MediaEnded += (_, _) => Ended?.Invoke(this, new AudioSourceEventArgs(Interlocked.Read(ref _source)));
        _player.MediaFailed += (_, e) =>
        {
            var message = string.IsNullOrWhiteSpace(e.ErrorMessage) ? e.Error.ToString() : e.ErrorMessage;
            CrashLog.Info($"Playback failed: {message} (0x{e.ExtendedErrorCode?.HResult:X8})");
            Failed?.Invoke(this, new AudioFailedEventArgs(Interlocked.Read(ref _source), message));
        };
    }

    public event EventHandler<AudioSourceEventArgs>? Ended;
    public event EventHandler<AudioFailedEventArgs>? Failed;

    /// <summary>The underlying player, for the system media controls.</summary>
    public MediaPlayer MediaPlayer => _player;

    public long Open(string filePath)
    {
        ObjectDisposedException.ThrowIf(_disposed, this);
        var path = Path.GetFullPath(filePath);
        MediaSource? media = null;
        lock (_gate)
        {
            if (_preloaded is { } preloaded && string.Equals(preloaded.Path, path, StringComparison.OrdinalIgnoreCase))
            {
                media = preloaded.Source;
                _preloaded = null;
            }
        }
        media ??= MediaSource.CreateFromUri(new Uri(path));
        var source = Interlocked.Increment(ref _source); // events from here on are about the new file
        _pendingSeek.Reset();
        var previous = _player.Source as IDisposable;
        _player.Source = media;
        previous?.Dispose();
        return source;
    }

    /// <summary>Gets <paramref name="filePath"/> ready to play next (null: nothing next). Never throws.</summary>
    public void Preload(string? filePath)
    {
        if (_disposed) return;
        MediaSource? dropped = null;
        try
        {
            var path = filePath is null ? null : Path.GetFullPath(filePath);
            lock (_gate)
            {
                if (_preloaded is { } current && path is not null && string.Equals(current.Path, path, StringComparison.OrdinalIgnoreCase)) return;
                dropped = _preloaded?.Source;
                _preloaded = null;
                if (path is null || !File.Exists(path)) return;
                var media = MediaSource.CreateFromUri(new Uri(path));
                _preloaded = (path, media);
                _ = OpenQuietlyAsync(media);
            }
        }
        catch (Exception ex)
        {
            CrashLog.Info($"Could not get the next song ready: {ex.Message}");
        }
        finally
        {
            dropped?.Dispose();
        }
    }

    /// <summary>Parses the file and fills the buffer now; a file that can't be read fails later, in Open/Play, as before.</summary>
    private static async Task OpenQuietlyAsync(MediaSource media)
    {
        try
        {
            await media.OpenAsync();
        }
        catch (Exception ex)
        {
            CrashLog.Info($"Preloading the next song failed: {ex.Message}");
        }
    }

    public void Play() => _player.Play();

    public void Pause() => _player.Pause();

    public void Seek(TimeSpan position)
    {
        position = position < TimeSpan.Zero ? TimeSpan.Zero : position;
        var session = _player.PlaybackSession;
        if (_pendingSeek.Request(position, CanSeek(session))) session.Position = position;
    }

    private static bool CanSeek(MediaPlaybackSession session) => session.CanSeek || session.NaturalDuration > TimeSpan.Zero;

    /// <summary>Does the seek that came before the file was open, once it is. Runs on MediaPlayer's own thread.</summary>
    private void ApplyPendingSeek()
    {
        if (_disposed) return;
        try
        {
            var session = _player.PlaybackSession;
            if (_pendingSeek.TakeWhenSeekable(CanSeek(session)) is { } position) session.Position = position;
        }
        catch (Exception ex)
        {
            CrashLog.Info($"Could not go back to the saved place in the song: {ex.Message}");
        }
    }

    /// <summary>A seek still held (before MediaOpened) is where the song will play from.</summary>
    public TimeSpan Position => _pendingSeek.Position(_player.PlaybackSession.Position);

    public TimeSpan Duration => _player.PlaybackSession.NaturalDuration;

    public double Volume
    {
        get => _player.Volume;
        set => _player.Volume = Math.Clamp(value, 0, 1);
    }

    /// <summary>Never throws: CoreServices disposes this before the downloads and the library.</summary>
    public void Dispose()
    {
        if (_disposed) return;
        _disposed = true;
        try
        {
            lock (_gate)
            {
                _preloaded?.Source.Dispose();
                _preloaded = null;
            }
            (_player.Source as IDisposable)?.Dispose();
            _player.Source = null;
        }
        catch (Exception ex)
        {
            CrashLog.Info($"Could not release the last song at shutdown: {ex.Message}");
        }
        try
        {
            _player.Dispose();
        }
        catch (Exception ex)
        {
            CrashLog.Info($"Could not close the media player at shutdown: {ex.Message}");
        }
    }
}
