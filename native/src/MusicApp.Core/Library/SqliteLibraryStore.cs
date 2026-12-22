namespace MusicApp.Core.Library;

public sealed record LibraryStoreOptions
{
    public ILikedPlaylistPreference? LikedPlaylist { get; init; }
    public Func<DateTimeOffset>? Clock { get; init; }
}

public sealed class SqliteLibraryStore : ILibraryStore, IDisposable
{
    private SqliteLibraryStore() { }

    public static SqliteLibraryStore Open(string databaseFile, LibraryStoreOptions? options = null) => throw new NotImplementedException();

    public bool IsReadOnly => throw new NotImplementedException();
    public string? Problem => throw new NotImplementedException();

#pragma warning disable CS0067
    public event EventHandler? Changed;
#pragma warning restore CS0067

    public Task<IReadOnlyList<Song>> GetSongsAsync(CancellationToken ct = default) => throw new NotImplementedException();
    public Task<Song?> FindByVideoIdAsync(string videoId, CancellationToken ct = default) => throw new NotImplementedException();
    public Task<Song> AddSongAsync(NewSong song, CancellationToken ct = default) => throw new NotImplementedException();
    public Task DeleteSongAsync(long songId, bool deleteFile, CancellationToken ct = default) => throw new NotImplementedException();
    public Task<IReadOnlyList<Playlist>> GetPlaylistsAsync(CancellationToken ct = default) => throw new NotImplementedException();
    public Task<IReadOnlyList<Song>> GetPlaylistSongsAsync(long playlistId, CancellationToken ct = default) => throw new NotImplementedException();
    public Task<Playlist> CreatePlaylistAsync(string name, CancellationToken ct = default) => throw new NotImplementedException();
    public Task RenamePlaylistAsync(long playlistId, string name, CancellationToken ct = default) => throw new NotImplementedException();
    public Task DeletePlaylistAsync(long playlistId, CancellationToken ct = default) => throw new NotImplementedException();
    public Task AddToPlaylistAsync(long playlistId, long songId, CancellationToken ct = default) => throw new NotImplementedException();
    public Task RemoveFromPlaylistAsync(long playlistId, long songId, CancellationToken ct = default) => throw new NotImplementedException();
    public Task<bool> IsLikedAsync(long songId, CancellationToken ct = default) => throw new NotImplementedException();
    public Task<bool> ToggleLikeAsync(long songId, CancellationToken ct = default) => throw new NotImplementedException();
    public void Dispose() { }
}
