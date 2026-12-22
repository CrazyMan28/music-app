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
/// The saved session, as JSON in <see cref="Platform.AppPaths.PlaybackSessionFile"/>, and the place in the song in
/// a small file next to it (<see cref="PositionFile"/>), so the position can be saved often without writing the
/// whole queue. Both are saved atomically (temp file, then rename). A position saved for another queue is
/// ignored. A missing, broken or inconsistent file is no session. Never throws for a file problem.
/// </summary>
public sealed class PlaybackSessionStore(string file)
{
    /// <summary>The position, and which queue and place it belongs to.</summary>
    private sealed record SavedPosition(string Place, long PositionMs);

    public string File { get; } = file;

    public string PositionFile => File + ".position";

    public PlaybackSnapshot? Load()
    {
        try
        {
            if (!System.IO.File.Exists(File)) return null;
            var snapshot = JsonSerializer.Deserialize<PlaybackSnapshot>(System.IO.File.ReadAllText(File));
            if (snapshot is not { IsValid: true }) return null;
            return LoadPosition() is { } position && position.Place == PlaceOf(snapshot) && position.PositionMs >= 0
                ? snapshot with { PositionMs = position.PositionMs }
                : snapshot;
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException or JsonException or NotSupportedException)
        {
            return null;
        }
    }

    private SavedPosition? LoadPosition()
    {
        try
        {
            return System.IO.File.Exists(PositionFile) ? JsonSerializer.Deserialize<SavedPosition>(System.IO.File.ReadAllText(PositionFile)) : null;
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException or JsonException or NotSupportedException)
        {
            return null; // the queue file's own position then
        }
    }

    /// <summary>Saves the whole session. False when it could not be written (the previous session stays).</summary>
    public bool Save(PlaybackSnapshot snapshot)
    {
        // The old position goes first: left behind, it would override this one for the same queue.
        if (!Delete(PositionFile)) return false;
        return WriteAtomically(File, JsonSerializer.Serialize(snapshot));
    }

    /// <summary>
    /// Saves only <paramref name="snapshot"/>'s position, for the queue <see cref="Save"/> wrote last (the whole
    /// session when there is none yet). False when it could not be written.
    /// </summary>
    public bool SavePosition(PlaybackSnapshot snapshot)
    {
        if (!System.IO.File.Exists(File)) return Save(snapshot);
        return WriteAtomically(PositionFile, JsonSerializer.Serialize(new SavedPosition(PlaceOf(snapshot), snapshot.PositionMs)));
    }

    public void Clear()
    {
        Delete(PositionFile);
        Delete(File);
    }

    /// <summary>Which queue, order, shuffle and place a position belongs to (the same as <see cref="PlaybackSnapshot.SamePlace"/>).</summary>
    private static string PlaceOf(PlaybackSnapshot snapshot)
    {
        var hash = 14695981039346656037UL; // FNV-1a over the ids and the order
        foreach (var id in snapshot.QueueSongIds) hash = (hash ^ (ulong)id) * 1099511628211UL;
        foreach (var i in snapshot.OriginalOrder) hash = (hash ^ (ulong)(uint)i ^ 0x8000_0000_0000_0000UL) * 1099511628211UL;
        return string.Create(System.Globalization.CultureInfo.InvariantCulture,
            $"{snapshot.Index}/{snapshot.QueueSongIds.Count}/{snapshot.Shuffle}/{hash:x16}");
    }

    private static bool WriteAtomically(string path, string text)
    {
        var tmp = path + ".tmp";
        try
        {
            System.IO.File.WriteAllText(tmp, text);
            System.IO.File.Move(tmp, path, overwrite: true);
            return true;
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException)
        {
            Delete(tmp);
            return false;
        }
    }

    private static bool Delete(string path)
    {
        try
        {
            System.IO.File.Delete(path);
            return true;
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException)
        {
            return false;
        }
    }
}

/// <summary>
/// "Resume where you left off". <see cref="RestoreAsync"/> (at startup, when
/// <see cref="AppSettings.ResumePlaybackOnStart"/> is on) loads the saved queue paused where it was; songs
/// deleted since are dropped. <see cref="Start"/> keeps the file up to date: a change of queue, song or
/// shuffle and a pause are saved at once, the position every <see cref="SaveInterval"/> while playing (only the
/// small position file, and only when it moved), and once more on <see cref="Dispose"/> (app exit). Stopping the
/// player forgets the session. The files are written on the thread pool, one write at a time in order, never on
/// the thread that changed the player (often the UI thread); <see cref="Dispose"/> waits for them.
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
    /// <summary>The writes, chained so they happen in order.</summary>
    private Task _writes = Task.CompletedTask;
    /// <summary>A write was queued since the last Clear: there may be a file to clear.</summary>
    private bool _mayHaveFile;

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
            _mayHaveFile = true; // it was just read: Stop must clear it
            if (!_started && _player.Snapshot() is { } restored && restored.SamePlace(snapshot) && restored.PositionMs == snapshot.PositionMs)
                _saved = restored;
        }
        return true;
    }

    /// <summary>Completes when every save queued so far is on disk (or failed).</summary>
    public Task WhenSavedAsync()
    {
        lock (_gate) return _writes;
    }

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
                if (_mayHaveFile) Enqueue(_store.Clear);
                _mayHaveFile = false;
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

    /// <summary>Queues the write: nothing when nothing changed, only the position when only it moved. Call under the lock.</summary>
    private void SaveLocked(PlaybackSnapshot snapshot)
    {
        var previous = _saved;
        var samePlace = previous is not null && previous.SamePlace(snapshot);
        if (samePlace && previous!.PositionMs == snapshot.PositionMs) return;
        _saved = snapshot;
        _mayHaveFile = true;
        Enqueue(() =>
        {
            if (samePlace ? _store.SavePosition(snapshot) : _store.Save(snapshot)) return;
            lock (_gate)
            {
                if (ReferenceEquals(_saved, snapshot)) _saved = null; // not on disk: write it all next time
            }
        });
    }

    /// <summary>Runs <paramref name="write"/> on the thread pool after the writes queued before it. Call under the lock.</summary>
    private void Enqueue(Action write) =>
        _writes = _writes.ContinueWith(_ => write(), CancellationToken.None, TaskContinuationOptions.None, TaskScheduler.Default);

    /// <summary>Saves the final position and stops. Call before the player is disposed.</summary>
    public void Dispose()
    {
        PlaybackSnapshot? final;
        PlaybackSnapshot? saved;
        Task pending;
        lock (_gate)
        {
            if (_disposed) return;
            _disposed = true;
            _ticker?.Dispose();
            _ticker = null;
            if (!_started) return;
            final = _player.Snapshot();
            pending = _writes;
        }
        _player.Changed -= OnChanged;
        // The last word must be this one: let the queued writes finish first (they are quick).
        try
        {
            pending.Wait(TimeSpan.FromSeconds(2));
        }
        catch (AggregateException)
        {
            // A failed write: the final save below still goes ahead.
        }
        if (final is null) return;
        lock (_gate) saved = _saved; // after the queued writes: one that failed has cleared it
        if (saved is not null && saved.SamePlace(final)) _store.SavePosition(final);
        else _store.Save(final);
    }
}
