using MusicApp.Core.Library;
using MusicApp.Core.Settings;

namespace MusicApp.Core.Playback;

/// <summary>
/// The player: a queue over one <see cref="IAudioOutput"/>. Rules from the old PC player
/// (shared/src/desktopMain/.../playback/DesktopPlaybackManager.kt): Next and Previous wrap around, a song
/// ending moves on per <see cref="Repeat"/> (Off stops after the last song, All wraps, One replays). Native
/// additions: Previous restarts the song after <see cref="RestartThreshold"/>, shuffle keeps the current
/// song and shuffles the rest (off restores the order), a song that fails is skipped and reported, and
/// volume, shuffle and repeat are saved in settings.
/// </summary>
/// <remarks>
/// Thread-safe: every member may be called from any thread, and audio events may arrive on any thread.
/// <see cref="IPlaybackController.Changed"/> and <see cref="IPlaybackController.Error"/> are raised outside
/// the lock. The audio output and media controls belong to the caller; <see cref="Dispose"/> only detaches.
/// </remarks>
public sealed class PlaybackController : IPlaybackController
{
    /// <summary>Previous restarts the current song when it is further in than this.</summary>
    public static readonly TimeSpan RestartThreshold = TimeSpan.FromSeconds(3);

    /// <summary>A volume change is saved this long after the last one (a slider drag is one save).</summary>
    public static readonly TimeSpan VolumeSaveDelay = TimeSpan.FromMilliseconds(500);

    /// <summary>One place in the queue; the same song can be queued twice.</summary>
    private sealed class Entry(Song song)
    {
        public Song Song { get; } = song;
    }

    private readonly IAudioOutput _audio;
    private readonly ISystemMediaControls _media;
    private readonly ISettingsStore _settings;
    private readonly Random _random;
    private readonly ITimer _volumeSave;
    private readonly Lock _gate = new();
    private readonly Lock _preloadGate = new();
    private string? _preloadedPath;

    private List<Entry> _original = [];
    private List<Entry> _queue = [];
    private int _index = -1;
    private bool _playing;
    private bool _shuffle;
    private RepeatMode _repeat;
    private double _volume;
    private string? _lastError;
    private int _failuresInARow;
    private bool _volumeUnsaved;
    /// <summary>The current entry is not open in the output (its open or playback failed).</summary>
    private bool _notOpen;
    /// <summary>The output's number for the file of the current entry; events about any other are stale.</summary>
    private long _source = -1;
    private volatile bool _disposed;
    private readonly ILoudnessAnalyzer? _loudness;
    private readonly Dictionary<string, double> _gainCache = new(StringComparer.Ordinal);
    private bool _normalize;
    private double _songGain = 1;
    private double _fadeGain = 1;
    private bool _stopAfterCurrent;
    private int _crossfade;
    /// <summary>The volume before <see cref="ToggleMute"/> muted; null when not muted that way.</summary>
    private double? _beforeMute;
    /// <summary>
    /// The restored place, while the output still reports 0:00 for it: an output may not seek before the file
    /// is open (Windows' MediaPlayer before MediaOpened), and the saved session must not become 0:00 meanwhile.
    /// </summary>
    private TimeSpan? _heldPosition;

    /// <param name="random">Shuffle order source; tests pass a seeded one.</param>
    /// <param name="time">The clock for saving the volume (tests pass a fake one).</param>
    public PlaybackController(IAudioOutput audio, ISystemMediaControls mediaControls, ISettingsStore settings, Random? random = null, TimeProvider? time = null, ILoudnessAnalyzer? loudness = null)
    {
        _audio = audio;
        _media = mediaControls;
        _settings = settings;
        _random = random ?? new Random();
        _volumeSave = (time ?? TimeProvider.System).CreateTimer(_ => SaveVolume(), null, Timeout.InfiniteTimeSpan, Timeout.InfiniteTimeSpan);

        var saved = settings.Current;
        _shuffle = saved.Shuffle;
        _repeat = saved.Repeat;
        _volume = Math.Clamp(saved.Volume, 0, 1);
        _normalize = saved.NormalizeVolume;
        _loudness = loudness;
        _audio.Volume = _volume;
        _crossfade = saved.CrossfadeSeconds;
        if (_audio is ICrossfadeAudioOutput crossfading) crossfading.Crossfade = Playback.Crossfade.Length(_crossfade);
        _settings.Changed += OnSettingsChanged;

        _audio.Ended += OnEnded;
        _audio.Failed += OnFailed;
        _media.ButtonPressed += OnButton;
    }

    public event EventHandler? Changed;
    public event EventHandler<string>? Error;

    public string? LastError { get { lock (_gate) return _lastError; } }

    public NowPlaying? Current
    {
        get
        {
            lock (_gate)
            {
                if (_index < 0) return null;
                var song = _queue[_index].Song;
                var duration = _audio.Duration;
                // Before the engine has read the file it doesn't know the length: the library does.
                if (duration <= TimeSpan.Zero && song.DurationMs > 0) duration = TimeSpan.FromMilliseconds(song.DurationMs);
                return new NowPlaying(song, _playing, PositionLocked(), duration);
            }
        }
    }

    public IReadOnlyList<Song> Queue { get { lock (_gate) return _queue.Select(e => e.Song).ToList(); } }

    public int QueueIndex { get { lock (_gate) return _index; } }

    public Song? Upcoming { get { lock (_gate) return UpcomingEntry()?.Song; } }

    /// <summary>The entry that plays when the current one ends. Call under the lock.</summary>
    private Entry? UpcomingEntry()
    {
        if (_index < 0) return null;
        if (_repeat == RepeatMode.One) return _queue[_index];
        if (_index < _queue.Count - 1) return _queue[_index + 1];
        return _repeat == RepeatMode.All ? _queue[0] : null;
    }

    public bool Shuffle
    {
        get { lock (_gate) return _shuffle; }
        set
        {
            lock (_gate)
            {
                if (_shuffle == value) return;
                _shuffle = value;
                if (_index >= 0)
                {
                    var current = _queue[_index];
                    if (value)
                    {
                        _queue = [current, .. Shuffled(_original.Where(e => e != current))];
                        _index = 0;
                    }
                    else
                    {
                        _queue = _original.ToList();
                        _index = _queue.IndexOf(current);
                    }
                }
            }
            _settings.Update(s => s with { Shuffle = value });
            Notify();
        }
    }

    public RepeatMode Repeat
    {
        get { lock (_gate) return _repeat; }
        set
        {
            lock (_gate)
            {
                if (_repeat == value) return;
                _repeat = value;
            }
            _settings.Update(s => s with { Repeat = value });
            Notify();
        }
    }

    /// <summary>A fade applied on top of <see cref="Volume"/> (sleep timer, crossfade), 0..1; never saved.</summary>
    public double FadeGain
    {
        get { lock (_gate) return _fadeGain; }
        set
        {
            lock (_gate)
            {
                _fadeGain = double.IsNaN(value) ? 1 : Math.Clamp(value, 0, 1);
                ApplyVolume();
            }
        }
    }

    /// <summary>The current song's loudness correction (1 = none), from its ReplayGain tags while "Normalize volume" is on.</summary>
    public double SongGain { get { lock (_gate) return _songGain; } }

    /// <summary>When the current song ends, stop (paused, the next song ready) instead of playing on. Clears itself.</summary>
    public bool StopAfterCurrent
    {
        get { lock (_gate) return _stopAfterCurrent; }
        set
        {
            lock (_gate)
            {
                if (_stopAfterCurrent == value) return;
                _stopAfterCurrent = value;
            }
            Notify();
        }
    }

    /// <summary>Sets the output to volume × song gain × fade, at most full volume. Call under the lock.</summary>
    private void ApplyVolume() => _audio.Volume = Math.Clamp(_volume * _songGain * _fadeGain, 0, 1);

    /// <summary>The loudness correction for <paramref name="path"/>, read once per file. Call under the lock.</summary>
    private double GainFor(string path)
    {
        if (!_normalize || _loudness is null) return 1;
        if (!_gainCache.TryGetValue(path, out var gain))
        {
            double? db;
            try
            {
                db = _loudness.TrackGainDb(path);
            }
#pragma warning disable CA1031 // any failure to read the tags (TagLib throws all sorts for damaged files) means no correction
            catch (Exception)
            {
                db = null;
            }
#pragma warning restore CA1031
            // ReplayGain beyond ±24 dB is a broken tag, not a quiet song.
            gain = db is { } d && Math.Abs(d) <= 24 ? Math.Pow(10, d / 20) : 1;
            _gainCache[path] = gain;
        }
        return gain;
    }

    private void OnSettingsChanged(object? sender, AppSettings settings)
    {
        lock (_gate)
        {
            if (_disposed) return;
            if (settings.CrossfadeSeconds != _crossfade)
            {
                _crossfade = settings.CrossfadeSeconds;
                if (_audio is ICrossfadeAudioOutput crossfading) crossfading.Crossfade = Playback.Crossfade.Length(_crossfade);
            }
            if (settings.NormalizeVolume == _normalize) return;
            _normalize = settings.NormalizeVolume;
            _songGain = _index < 0 ? 1 : GainFor(_queue[_index].Song.LocalPath);
            ApplyVolume();
        }
    }

    /// <summary>A volume set this way is the volume now: the mute memory (<see cref="ToggleMute"/>) goes.</summary>
    public double Volume
    {
        get { lock (_gate) return _volume; }
        set
        {
            lock (_gate)
            {
                _beforeMute = null;
                SetVolumeLocked(double.IsNaN(value) ? 0 : value);
            }
            Notify();
        }
    }

    /// <summary>Unmuting when there is no volume to go back to (it was dragged to zero).</summary>
    public const double UnmuteVolume = 0.5;

    public void ToggleMute()
    {
        lock (_gate)
        {
            if (_volume > 0)
            {
                _beforeMute = _volume;
                SetVolumeLocked(0);
            }
            else
            {
                SetVolumeLocked(_beforeMute is > 0 ? _beforeMute.Value : UnmuteVolume);
                _beforeMute = null;
            }
        }
        Notify();
    }

    /// <summary>Sets and applies the volume, and saves it once it stops changing. Call under the lock.</summary>
    private void SetVolumeLocked(double volume)
    {
        _volume = Math.Clamp(volume, 0, 1);
        ApplyVolume();
        // Saving is a file write: once the slider has stopped moving, not on every tick.
        _volumeUnsaved = true;
        if (!_disposed) _volumeSave.Change(VolumeSaveDelay, Timeout.InfiniteTimeSpan);
    }

    public void PlayQueue(IReadOnlyList<Song> songs, int startIndex)
    {
        if (songs.Count == 0) return;
        List<string> errors;
        lock (_gate)
        {
            var start = Math.Clamp(startIndex, 0, songs.Count - 1);
            _original = songs.Select(s => new Entry(s)).ToList();
            var first = _original[start];
            _queue = _shuffle ? [first, .. Shuffled(_original.Where(e => e != first))] : _original.ToList();
            errors = PlayFrom(_queue.IndexOf(first), userAction: true);
        }
        Raise(errors);
    }

    public void PlayAt(int queueIndex)
    {
        List<string> errors;
        lock (_gate)
        {
            if (queueIndex < 0 || queueIndex >= _queue.Count) return;
            errors = PlayFrom(queueIndex, userAction: true);
        }
        Raise(errors);
    }

    /// <summary>The queue and place for "Resume where you left off"; null when nothing is loaded.</summary>
    public PlaybackSnapshot? Snapshot()
    {
        lock (_gate)
        {
            if (_index < 0) return null;
            var positions = new Dictionary<Entry, int>(ReferenceEqualityComparer.Instance);
            for (var i = 0; i < _queue.Count; i++) positions[_queue[i]] = i;
            return new PlaybackSnapshot(
                _queue.Select(e => e.Song.Id).ToList(),
                _original.Select(e => positions[e]).ToList(),
                _shuffle,
                _index,
                (long)Math.Max(0, PositionLocked().TotalMilliseconds));
        }
    }

    /// <summary>Loads a saved queue, paused at its place. Songs missing from <paramref name="songs"/> (deleted) are dropped. False when none is left.</summary>
    public bool Restore(PlaybackSnapshot snapshot, IReadOnlyDictionary<long, Song> songs)
    {
        if (!snapshot.IsValid) return false;
        var entries = snapshot.QueueSongIds.Select(id => songs.TryGetValue(id, out var s) ? new Entry(s) : null).ToList();
        var position = TimeSpan.FromMilliseconds(snapshot.PositionMs);
        var current = entries[snapshot.Index];
        if (current is null)
        {
            // The song that was playing is gone: go on with the next one left, from its start.
            position = TimeSpan.Zero;
            current = entries.Skip(snapshot.Index + 1).FirstOrDefault(e => e is not null)
                ?? entries.Take(snapshot.Index).LastOrDefault(e => e is not null);
            if (current is null) return false;
        }
        bool shuffleChanged;
        lock (_gate)
        {
            if (_disposed) return false;
            _queue = entries.OfType<Entry>().ToList();
            _original = snapshot.OriginalOrder.Select(i => entries[i]).OfType<Entry>().ToList();
            shuffleChanged = _shuffle != snapshot.Shuffle;
            _shuffle = snapshot.Shuffle;
            _lastError = null;
            _failuresInARow = 0;
            OpenPaused(_queue.IndexOf(current), position);
        }
        if (shuffleChanged) _settings.Update(s => s with { Shuffle = snapshot.Shuffle });
        Notify();
        return true;
    }

    public void PlayNext(Song song) => Insert(song, next: true);

    public void AddToQueue(Song song) => Insert(song, next: false);

    private void Insert(Song song, bool next)
    {
        bool nothingLoaded;
        lock (_gate)
        {
            nothingLoaded = _index < 0;
            if (!nothingLoaded)
            {
                var entry = new Entry(song);
                if (next)
                {
                    var current = _queue[_index];
                    _queue.Insert(_index + 1, entry);
                    _original.Insert(_original.IndexOf(current) + 1, entry);
                }
                else
                {
                    _queue.Add(entry);
                    _original.Add(entry);
                }
            }
        }
        if (nothingLoaded) PlayQueue([song], 0);
        else Notify();
    }

    public void TogglePlayPause()
    {
        bool playing;
        lock (_gate) playing = _playing;
        if (playing) Pause();
        else Play();
    }

    public void Play()
    {
        List<string> errors = [];
        lock (_gate)
        {
            if (_index < 0) return;
            if (_notOpen)
            {
                // After a failure the output holds no file, and Play alone would be silent: open it again.
                errors = PlayFrom(_index, userAction: true);
            }
            else
            {
                // A restore whose seek the output couldn't do yet: ask again, now that it may have opened the file.
                if (_heldPosition is { } held && _audio.Position <= TimeSpan.Zero) _audio.Seek(held);
                _audio.Play();
                _playing = true;
            }
        }
        Raise(errors);
    }

    public void Pause()
    {
        lock (_gate)
        {
            if (_index < 0) return;
            _audio.Pause();
            _playing = false;
        }
        Notify();
    }

    public void Previous()
    {
        List<string> errors;
        lock (_gate)
        {
            if (_index < 0) return;
            if (PositionLocked() > RestartThreshold)
            {
                _heldPosition = null;
                _audio.Seek(TimeSpan.Zero);
                errors = [];
            }
            else
            {
                errors = PlayFrom((_index - 1 + _queue.Count) % _queue.Count, userAction: true);
            }
        }
        Raise(errors);
    }

    public void Next()
    {
        List<string> errors;
        lock (_gate)
        {
            if (_index < 0) return;
            errors = PlayFrom((_index + 1) % _queue.Count, userAction: true);
        }
        Raise(errors);
    }

    public void Seek(TimeSpan position)
    {
        lock (_gate)
        {
            if (_index < 0) return;
            _heldPosition = null;
            _audio.Seek(position < TimeSpan.Zero ? TimeSpan.Zero : position);
        }
        Notify();
    }

    public void Stop()
    {
        lock (_gate)
        {
            if (_index >= 0) _audio.Pause();
            _original = [];
            _queue = [];
            _index = -1;
            _playing = false;
            _heldPosition = null;
            _stopAfterCurrent = false; // nothing is current: "stop after this song" has nothing left to do
        }
        Notify();
    }

    private void OnEnded(object? sender, AudioSourceEventArgs e)
    {
        List<string> errors = [];
        lock (_gate)
        {
            if (_disposed || _index < 0 || e.Source != _source) return;
            _failuresInARow = 0;
            if (_stopAfterCurrent)
            {
                _stopAfterCurrent = false;
                _playing = false;
                _audio.Pause();
                var next = _repeat == RepeatMode.One ? null : UpcomingEntry();
                if (next is null) _audio.Seek(TimeSpan.Zero);
                else OpenPaused(_queue.IndexOf(next), TimeSpan.Zero);
                errors = [];
            }
            else switch (_repeat)
            {
                case RepeatMode.One:
                    _audio.Seek(TimeSpan.Zero);
                    _audio.Play();
                    _playing = true;
                    break;
                case RepeatMode.All:
                    errors = PlayFrom((_index + 1) % _queue.Count, userAction: false);
                    break;
                default:
                    if (_index < _queue.Count - 1)
                    {
                        errors = PlayFrom(_index + 1, userAction: false);
                    }
                    else
                    {
                        // Pause first: after the end the output may still be playing (GStreamer's playbin
                        // is), and a rewind would start the song again while the player says paused.
                        _playing = false;
                        _audio.Pause();
                        _audio.Seek(TimeSpan.Zero);
                    }
                    break;
            }
        }
        Raise(errors);
    }

    private void OnFailed(object? sender, AudioFailedEventArgs e)
    {
        var message = e.Message;
        List<string> errors = [];
        lock (_gate)
        {
            if (_disposed || _index < 0 || e.Source != _source) return;
            if (SkipAfterFailure(message, errors)) errors.AddRange(PlayFrom(_index, userAction: false));
        }
        Raise(errors);
    }

    private void OnButton(object? sender, MediaButton button)
    {
        if (_disposed) return;
        switch (button)
        {
            case MediaButton.Play: Play(); break;
            case MediaButton.Pause: Pause(); break;
            case MediaButton.PlayPause: TogglePlayPause(); break;
            case MediaButton.Next: Next(); break;
            case MediaButton.Previous: Previous(); break;
            case MediaButton.Stop: Stop(); break;
        }
    }

    /// <summary>The current song's position: the output's, or the restored place while the output still says 0:00. Call under the lock.</summary>
    private TimeSpan PositionLocked()
    {
        var position = _audio.Position;
        if (_heldPosition is not { } held) return position;
        if (position > TimeSpan.Zero)
        {
            _heldPosition = null; // the output got there (or plays on from where it is)
            return position;
        }
        return held;
    }

    /// <summary>Loads the entry at <paramref name="index"/> without playing it, at <paramref name="position"/>. Call under the lock.</summary>
    private void OpenPaused(int index, TimeSpan position)
    {
        _index = index;
        _playing = false;
        _heldPosition = null;
        var song = _queue[index].Song;
        try
        {
            _source = -1;
            _source = _audio.Open(song.LocalPath);
            _notOpen = false;
            _songGain = GainFor(song.LocalPath);
            ApplyVolume();
            if (position > TimeSpan.Zero)
            {
                _audio.Seek(position);
                if (_audio.Position <= TimeSpan.Zero) _heldPosition = position;
            }
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException or InvalidOperationException or ArgumentException)
        {
            _notOpen = true; // Play opens it again, and skips it when it still fails
        }
    }

    /// <summary>Opens and plays the entry at <paramref name="index"/>, skipping songs that fail. Call under the lock.</summary>
    private List<string> PlayFrom(int index, bool userAction)
    {
        var errors = new List<string>();
        if (userAction)
        {
            _failuresInARow = 0;
            _lastError = null;
        }
        _index = index;
        _heldPosition = null;
        while (true)
        {
            var song = _queue[_index].Song;
            try
            {
                _source = -1;
                _source = _audio.Open(song.LocalPath);
                _notOpen = false;
                _songGain = GainFor(song.LocalPath);
                ApplyVolume();
                _audio.Play();
                _playing = true;
                return errors;
            }
            catch (Exception e)
            {
                if (!SkipAfterFailure($"Couldn't play \"{song.Title}\": {e.Message}", errors)) return errors;
            }
        }
    }

    /// <summary>Records a failure; true when there is a next song to try. Call under the lock.</summary>
    private bool SkipAfterFailure(string message, List<string> errors)
    {
        _lastError = message;
        errors.Add(message);
        _playing = false;
        _notOpen = true;
        _failuresInARow++;
        if (_failuresInARow >= _queue.Count) return false; // every song failed: stop rather than loop
        if (_index == _queue.Count - 1 && _repeat != RepeatMode.All) return false;
        _index = (_index + 1) % _queue.Count;
        return true;
    }

    private List<Entry> Shuffled(IEnumerable<Entry> entries)
    {
        var list = entries.ToList();
        for (var i = list.Count - 1; i > 0; i--)
        {
            var j = _random.Next(i + 1);
            (list[i], list[j]) = (list[j], list[i]);
        }
        return list;
    }

    private void Raise(List<string> errors)
    {
        if (!_disposed)
        {
            foreach (var error in errors) Error?.Invoke(this, error);
        }
        Notify();
    }

    private void Notify()
    {
        if (_disposed) return;
        PreloadUpcoming();
        _media.Update(Current);
        Changed?.Invoke(this, EventArgs.Empty);
    }

    /// <summary>Tells a preloading output about the next file when it changed (gapless playback).</summary>
    private void PreloadUpcoming()
    {
        if (_audio is not IPreloadingAudioOutput preloading) return;
        string? path;
        // Stopping after this song: nothing follows it, so a crossfade does not cut its end short.
        lock (_gate) path = _stopAfterCurrent ? null : UpcomingEntry()?.Song.LocalPath;
        lock (_preloadGate)
        {
            if (path == _preloadedPath) return;
            _preloadedPath = path;
            try
            {
                preloading.Preload(path);
            }
            catch (Exception e) when (e is IOException or UnauthorizedAccessException or InvalidOperationException)
            {
                // Only an optimisation: the song still opens normally when its turn comes.
            }
        }
    }

    private void SaveVolume()
    {
        double volume;
        lock (_gate)
        {
            if (!_volumeUnsaved) return;
            _volumeUnsaved = false;
            volume = _volume;
        }
        _settings.Update(s => s with { Volume = volume });
    }

    public void Dispose()
    {
        lock (_gate)
        {
            if (_disposed) return;
            _disposed = true;
        }
        _volumeSave.Dispose();
        SaveVolume();
        _audio.Ended -= OnEnded;
        _audio.Failed -= OnFailed;
        _media.ButtonPressed -= OnButton;
        _settings.Changed -= OnSettingsChanged;
    }
}
