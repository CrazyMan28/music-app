namespace MusicApp.Core.Library;

/// <summary>
/// The music library, stored in the SAME SQLite file the old PC app used
/// (<see cref="Platform.AppPaths.DatabaseFile"/>, schema version 3, see shared/schemas/.../3.json), so
/// installing the native app keeps every song and playlist. Never drops or recreates tables.
/// All members are thread-safe.
/// </summary>
public interface ILibraryStore
{
    /// <summary>Raised after any change, so screens can refresh.</summary>
    event EventHandler? Changed;

    Task<IReadOnlyList<Song>> GetSongsAsync(CancellationToken ct = default);
    Task<Song?> FindByVideoIdAsync(string videoId, CancellationToken ct = default);

    /// <summary>Adds a song (or returns the existing one with the same video id).</summary>
    Task<Song> AddSongAsync(NewSong song, CancellationToken ct = default);

    /// <summary>Removes the song from the library and every playlist; deletes its file when <paramref name="deleteFile"/>.</summary>
    Task DeleteSongAsync(long songId, bool deleteFile, CancellationToken ct = default);

    Task<IReadOnlyList<Playlist>> GetPlaylistsAsync(CancellationToken ct = default);
    Task<IReadOnlyList<Song>> GetPlaylistSongsAsync(long playlistId, CancellationToken ct = default);
    Task<Playlist> CreatePlaylistAsync(string name, CancellationToken ct = default);
    Task RenamePlaylistAsync(long playlistId, string name, CancellationToken ct = default);
    Task DeletePlaylistAsync(long playlistId, CancellationToken ct = default);
    Task AddToPlaylistAsync(long playlistId, long songId, CancellationToken ct = default);
    Task RemoveFromPlaylistAsync(long playlistId, long songId, CancellationToken ct = default);

    Task<bool> IsLikedAsync(long songId, CancellationToken ct = default);
    /// <summary>Adds to or removes from "Liked Songs" (created on first like). Returns the new state.</summary>
    Task<bool> ToggleLikeAsync(long songId, CancellationToken ct = default);
}

/// <summary>What is needed to add a downloaded song.</summary>
public sealed record NewSong(string Title, string Artist, string SourceVideoId, string LocalPath, long DurationMs, string? ThumbnailUrl);
