using MusicApp.Core.Library;

namespace MusicApp.Presentation.Tests.Fakes;

/// <summary>In-memory library with the same rules as the real one (unique video id, Liked Songs on first like).</summary>
internal sealed class FakeLibrary : ILibraryStore
{
    private readonly object _gate = new();
    private readonly List<Song> _songs = [];
    private readonly List<(Playlist Playlist, List<long> SongIds)> _playlists = [];
    private long _nextId = 1;

    public event EventHandler? Changed;

    public List<(long SongId, bool DeleteFile)> Deleted { get; } = [];
    public int GetSongsCalls { get; private set; }

    public Song Add(string title, string artist, long durationMs = 180_000, string? videoId = null)
    {
        lock (_gate)
        {
            var id = _nextId++;
            var song = new Song(id, title, artist, videoId ?? $"vid{id}", $@"C:\music\vid{id}.m4a", durationMs, DateTimeOffset.UnixEpoch.AddDays(id), null);
            _songs.Add(song);
            return song;
        }
    }

    public Playlist AddPlaylist(string name, params Song[] songs)
    {
        lock (_gate)
        {
            var playlist = new Playlist(_nextId++, name, DateTimeOffset.UnixEpoch, songs.Length);
            _playlists.Add((playlist, songs.Select(s => s.Id).ToList()));
            return playlist;
        }
    }

    public void RaiseChanged() => Changed?.Invoke(this, EventArgs.Empty);

    public Task<IReadOnlyList<Song>> GetSongsAsync(CancellationToken ct = default)
    {
        lock (_gate)
        {
            GetSongsCalls++;
            return Task.FromResult<IReadOnlyList<Song>>(_songs.ToList());
        }
    }

    public Task<Song?> FindByVideoIdAsync(string videoId, CancellationToken ct = default)
    {
        lock (_gate) return Task.FromResult(_songs.FirstOrDefault(s => s.SourceVideoId == videoId));
    }

    public Task<Song> AddSongAsync(NewSong song, CancellationToken ct = default)
    {
        lock (_gate)
        {
            var existing = _songs.FirstOrDefault(s => s.SourceVideoId == song.SourceVideoId);
            if (existing is not null) return Task.FromResult(existing);
            var added = new Song(_nextId++, song.Title, song.Artist, song.SourceVideoId, song.LocalPath, song.DurationMs, DateTimeOffset.UnixEpoch, song.ThumbnailUrl);
            _songs.Add(added);
            return Task.FromResult(added);
        }
    }

    public Task DeleteSongAsync(long songId, bool deleteFile, CancellationToken ct = default)
    {
        lock (_gate)
        {
            _songs.RemoveAll(s => s.Id == songId);
            foreach (var (_, ids) in _playlists) ids.Remove(songId);
            Deleted.Add((songId, deleteFile));
        }
        RaiseChanged();
        return Task.CompletedTask;
    }

    public Task<IReadOnlyList<Playlist>> GetPlaylistsAsync(CancellationToken ct = default)
    {
        lock (_gate)
        {
            return Task.FromResult<IReadOnlyList<Playlist>>(
                _playlists.Select(p => p.Playlist with { SongCount = p.SongIds.Count }).ToList());
        }
    }

    public Task<IReadOnlyList<Song>> GetPlaylistSongsAsync(long playlistId, CancellationToken ct = default)
    {
        lock (_gate)
        {
            var entry = _playlists.FirstOrDefault(p => p.Playlist.Id == playlistId);
            IReadOnlyList<Song> songs = entry.SongIds is null ? [] : entry.SongIds.Select(id => _songs.First(s => s.Id == id)).ToList();
            return Task.FromResult(songs);
        }
    }

    public Task<Playlist> CreatePlaylistAsync(string name, CancellationToken ct = default)
    {
        var playlist = AddPlaylist(name);
        RaiseChanged();
        return Task.FromResult(playlist);
    }

    public Task RenamePlaylistAsync(long playlistId, string name, CancellationToken ct = default)
    {
        lock (_gate)
        {
            var i = _playlists.FindIndex(p => p.Playlist.Id == playlistId);
            _playlists[i] = (_playlists[i].Playlist with { Name = name }, _playlists[i].SongIds);
        }
        RaiseChanged();
        return Task.CompletedTask;
    }

    public Task DeletePlaylistAsync(long playlistId, CancellationToken ct = default)
    {
        lock (_gate) _playlists.RemoveAll(p => p.Playlist.Id == playlistId);
        RaiseChanged();
        return Task.CompletedTask;
    }

    public Task AddToPlaylistAsync(long playlistId, long songId, CancellationToken ct = default)
    {
        lock (_gate)
        {
            var ids = _playlists.First(p => p.Playlist.Id == playlistId).SongIds;
            if (!ids.Contains(songId)) ids.Add(songId);
        }
        RaiseChanged();
        return Task.CompletedTask;
    }

    public Task RemoveFromPlaylistAsync(long playlistId, long songId, CancellationToken ct = default)
    {
        lock (_gate) _playlists.First(p => p.Playlist.Id == playlistId).SongIds.Remove(songId);
        RaiseChanged();
        return Task.CompletedTask;
    }

    public Task<bool> IsLikedAsync(long songId, CancellationToken ct = default)
    {
        lock (_gate)
        {
            var liked = _playlists.FirstOrDefault(p => p.Playlist.IsLiked);
            return Task.FromResult(liked.SongIds?.Contains(songId) ?? false);
        }
    }

    public Task<bool> ToggleLikeAsync(long songId, CancellationToken ct = default)
    {
        bool nowLiked;
        lock (_gate)
        {
            if (!_playlists.Any(p => p.Playlist.IsLiked)) AddPlaylist(Playlist.LikedName);
            var ids = _playlists.First(p => p.Playlist.IsLiked).SongIds;
            nowLiked = !ids.Remove(songId);
            if (nowLiked) ids.Add(songId);
        }
        RaiseChanged();
        return Task.FromResult(nowLiked);
    }
}
