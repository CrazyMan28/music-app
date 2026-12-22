using System.Text.Json;
using MusicApp.Core.Library;
using MusicApp.Core.Settings;

namespace MusicApp.Core.Playback;

/// <summary>The player's queue and place, as saved for "Resume where you left off".</summary>
/// <param name="QueueSongIds">Song ids in play order (shuffled order while shuffle is on).</param>
/// <param name="OriginalOrder">The unshuffled order, as positions in <paramref name="QueueSongIds"/>.</param>
/// <param name="Index">The current song's position in <paramref name="QueueSongIds"/>.</param>
public sealed record PlaybackSnapshot(IReadOnlyList<long> QueueSongIds, IReadOnlyList<int> OriginalOrder, bool Shuffle, int Index, long PositionMs)
{
    /// <summary>The same length, a permutation for <see cref="OriginalOrder"/>, and an index inside the queue.</summary>
    public bool IsValid =>
        QueueSongIds is { Count: > 0 } && OriginalOrder is not null && OriginalOrder.Count == QueueSongIds.Count
        && Index >= 0 && Index < QueueSongIds.Count && PositionMs >= 0
        && OriginalOrder.Order().SequenceEqual(Enumerable.Range(0, QueueSongIds.Count));

    /// <summary>The same queue, order, shuffle and place (the position aside).</summary>
    internal bool SamePlace(PlaybackSnapshot other) =>
        Index == other.Index && Shuffle == other.Shuffle
        && QueueSongIds.SequenceEqual(other.QueueSongIds) && OriginalOrder.SequenceEqual(other.OriginalOrder);
}

/// <summary>
/// The saved session, as JSON in <see cref="Platform.AppPaths.PlaybackSessionFile"/>. Saved atomically
/// (temp file, then rename). A missing, broken or inconsistent file is no session. Never throws for a file problem.
/// </summary>
public sealed class PlaybackSessionStore(string file)
{
    public string File { get; } = file;

    public PlaybackSnapshot? Load()
    {
        try
        {
            if (!System.IO.File.Exists(File)) return null;
            var snapshot = JsonSerializer.Deserialize<PlaybackSnapshot>(System.IO.File.ReadAllText(File));
            return snapshot is { IsValid: true } ? snapshot : null;
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException or JsonException or NotSupportedException)
        {
            return null;
        }
    }

    /// <summary>False when it could not be written (the previous session stays).</summary>
    public bool Save(PlaybackSnapshot snapshot)
    {
        var tmp = File + ".tmp";
        try
        {
            System.IO.File.WriteAllText(tmp, JsonSerializer.Serialize(snapshot));
            System.IO.File.Move(tmp, File, overwrite: true);
            return true;
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException)
        {
            try { System.IO.File.Delete(tmp); } catch (IOException) { } catch (UnauthorizedAccessException) { }
            return false;
        }
    }

    /// <summary>Red-phase stub.</summary>
    public bool SavePosition(PlaybackSnapshot snapshot) => Save(snapshot);

    public void Clear()
    {
        try { System.IO.File.Delete(File); } catch (IOException) { } catch (UnauthorizedAccessException) { }
    }
}

/// <summary>
/// "Resume where you left off". <see cref="RestoreAsync"/> (at startup, when
/// <see cref="AppSettings.ResumePlaybackOnStart"/> is on) loads the saved queue paused where it was; songs
/// deleted since are dropped. <see cref="Start"/> keeps the file up to date: a change of queue, song or
/// shuffle and a pause are saved at once, the position every <see cref="SaveInterval"/> while playing, and
/// once more on <see cref="Dispose"/> (app exit). Stopping the player forgets the session.
/// </summary>
public sealed class PlaybackResume : IDisposable
{
    public static readonly TimeSpan SaveInterval = TimeSpan.FromSeconds(5);

    private readonly PlaybackController _player;
    private readonly PlaybackSessionStore _store;
    private readonly ISettingsStore _settings;
    private readonly TimeProvider _time;
    private readonly Lock _gate = new();
    private ITimer? _ticker;
    private PlaybackSnapshot? _saved;
    private bool _wasPlaying;
    private bool _started;
    private bool _disposed;

    public PlaybackResume(PlaybackController player, PlaybackSessionStore store, ISettingsStore settings, TimeProvider? time = null)
    {
        _player = player;
        _store = store;
        _settings = settings;
        _time = time ?? TimeProvider.System;
    }

    /// <summary>Loads the saved session, paused. False when the setting is off, there is none, or every song in it is gone.</summary>
    public async Task<bool> RestoreAsync(ILibraryStore library, CancellationToken ct = default)
    {
        if (!_settings.Current.ResumePlaybackOnStart) return false;
        var snapshot = _store.Load();
        if (snapshot is null) return false;
        var songs = await library.GetSongsAsync(ct).ConfigureAwait(false);
        var byId = new Dictionary<long, Song>();
        foreach (var song in songs) byId.TryAdd(song.Id, song);
        if (!_player.Restore(snapshot, byId)) return false;
        // What was just restored is what the file says (unless songs were dropped): Start need not write it again.
        lock (_gate)
        {
            if (!_started && _player.Snapshot() is { } restored && restored.SamePlace(snapshot) && restored.PositionMs == snapshot.PositionMs)
                _saved = restored;
        }
        return true;
    }

    /// <summary>Red-phase stub.</summary>
    public Task WhenSavedAsync() => Task.CompletedTask;

    /// <summary>Starts saving the session as the player changes.</summary>
    public void Start()
    {
        lock (_gate)
        {
            if (_started || _disposed) return;
            _started = true;
            _ticker = _time.CreateTimer(_ => OnTick(), null, SaveInterval, SaveInterval);
        }
        _player.Changed += OnChanged;
        OnChanged(this, EventArgs.Empty);
    }

    private void OnChanged(object? sender, EventArgs e)
    {
        lock (_gate)
        {
            if (_disposed) return;
            var snapshot = _player.Snapshot();
            var playing = _player.Current?.IsPlaying ?? false;
            var wasPlaying = _wasPlaying;
            _wasPlaying = playing;
            if (snapshot is null)
            {
                if (_saved is not null) _store.Clear();
                _saved = null;
                return;
            }
            var save = _saved is null || !snapshot.SamePlace(_saved)
                || (wasPlaying && !playing) // paused: keep exactly where
                || (!playing && snapshot.PositionMs != _saved.PositionMs); // a seek while paused
            if (save) SaveLocked(snapshot);
        }
    }

    private void OnTick()
    {
        lock (_gate)
        {
            if (_disposed || _player.Current is not { IsPlaying: true }) return;
            if (_player.Snapshot() is { } snapshot) SaveLocked(snapshot);
        }
    }

    private void SaveLocked(PlaybackSnapshot snapshot)
    {
        if (_store.Save(snapshot)) _saved = snapshot;
    }

    /// <summary>Saves the final position and stops. Call before the player is disposed.</summary>
    public void Dispose()
    {
        lock (_gate)
        {
            if (_disposed) return;
            _disposed = true;
            _ticker?.Dispose();
            _ticker = null;
            if (!_started) return;
            if (_player.Snapshot() is { } snapshot) _store.Save(snapshot);
        }
        _player.Changed -= OnChanged;
    }
}
