using MusicApp.Core.Library;

namespace MusicApp.Core.Tests.Fakes;

/// <summary>An in-memory library. Thread-safe; records playlist additions.</summary>
public sealed class FakeLibraryStore : ILibraryStore
{
    private readonly Lock _gate = new();
    private readonly List<Song> _songs = [];
    private readonly List<Playlist> _playlists = [];
    private readonly Dictionary<long, List<long>> _playlistSongs = [];
    private long _nextId = 1;

    public event EventHandler? Changed;

    public List<(long PlaylistId, long SongId)> PlaylistAdds { get; } = [];
    public int AddSongCalls { get; private set; }
    /// <summary>When set, AddSongAsync throws it.</summary>
    public Exception? FailAdd { get; set; }

    public Song Seed(string videoId, string title = "Seeded", string artist = "Artist", string? path = null)
    {
        lock (_gate)
        {
            var song = new Song(_nextId++, title, artist, videoId, path ?? $"/music/{videoId}.m4a", 0, DateTimeOffset.UnixEpoch, null);
            _songs.Add(song);
            return song;
        }
    }

    public Task<IReadOnlyList<Song>> GetSongsAsync(CancellationToken ct = default)
    {
        lock (_gate) return Task.FromResult<IReadOnlyList<Song>>(_songs.ToList());
    }

    public Task<Song?> FindByVideoIdAsync(string videoId, CancellationToken ct = default)
    {
        lock (_gate) return Task.FromResult(_songs.FirstOrDefault(s => s.SourceVideoId == videoId));
    }

    public Task<Song> AddSongAsync(NewSong song, CancellationToken ct = default)
    {
        Song result;
        lock (_gate)
        {
            AddSongCalls++;
            if (FailAdd is { } e) return Task.FromException<Song>(e);
            result = _songs.FirstOrDefault(s => s.SourceVideoId == song.SourceVideoId)
                ?? new Song(_nextId++, song.Title, song.Artist, song.SourceVideoId, song.LocalPath, song.DurationMs, DateTimeOffset.UtcNow, song.ThumbnailUrl);
            if (!_songs.Contains(result)) _songs.Add(result);
        }
        Changed?.Invoke(this, EventArgs.Empty);
        return Task.FromResult(result);
    }

    public Task DeleteSongAsync(long songId, bool deleteFile, CancellationToken ct = default)
    {
        lock (_gate) _songs.RemoveAll(s => s.Id == songId);
        Changed?.Invoke(this, EventArgs.Empty);
        return Task.CompletedTask;
    }

    public Task<IReadOnlyList<Playlist>> GetPlaylistsAsync(CancellationToken ct = default)
    {
        lock (_gate) return Task.FromResult<IReadOnlyList<Playlist>>(_playlists.ToList());
    }

    public Task<IReadOnlyList<Song>> GetPlaylistSongsAsync(long playlistId, CancellationToken ct = default)
    {
        lock (_gate)
        {
            var ids = _playlistSongs.GetValueOrDefault(playlistId) ?? [];
            return Task.FromResult<IReadOnlyList<Song>>(ids.Select(id => _songs.First(s => s.Id == id)).ToList());
        }
    }

    public Task<Playlist> CreatePlaylistAsync(string name, CancellationToken ct = default)
    {
        lock (_gate)
        {
            var p = new Playlist(_nextId++, name, DateTimeOffset.UtcNow, 0);
            _playlists.Add(p);
            _playlistSongs[p.Id] = [];
            return Task.FromResult(p);
        }
    }

    public Task RenamePlaylistAsync(long playlistId, string name, CancellationToken ct = default) => Task.CompletedTask;
    public Task DeletePlaylistAsync(long playlistId, CancellationToken ct = default) => Task.CompletedTask;

    public Task AddToPlaylistAsync(long playlistId, long songId, CancellationToken ct = default)
    {
        lock (_gate)
        {
            PlaylistAdds.Add((playlistId, songId));
            if (!_playlistSongs.TryGetValue(playlistId, out var list)) _playlistSongs[playlistId] = list = [];
            if (!list.Contains(songId)) list.Add(songId);
        }
        return Task.CompletedTask;
    }

    public Task RemoveFromPlaylistAsync(long playlistId, long songId, CancellationToken ct = default) => Task.CompletedTask;
    public Task<bool> IsLikedAsync(long songId, CancellationToken ct = default) => Task.FromResult(false);
    public Task<bool> ToggleLikeAsync(long songId, CancellationToken ct = default) => Task.FromResult(true);
}
