using Microsoft.Data.Sqlite;

namespace MusicApp.Core.Library;

/// <summary>What the sync engine may do on the library's own connection while it holds the library's lock.</summary>
internal sealed class LibrarySyncAccess(SqliteLibraryStore store, SqliteConnection db)
{
    public SqliteConnection Db { get; } = db;

    /// <summary>The "Liked Songs" playlist id, found the way the library finds it.</summary>
    public long? LikedPlaylistId() => store.SyncLikedPlaylistId();

    /// <summary>The "Liked Songs" playlist, created the way the app creates it (PlaylistRepository.likedPlaylistIdOrCreate).</summary>
    public long EnsureLikedPlaylist(DateTimeOffset createdAt) => store.SyncEnsureLikedPlaylist(createdAt);

    /// <summary>Records that a playlist was deleted (forgets the liked id when it was that one).</summary>
    public void PlaylistDeleted(long id) => store.SyncPlaylistDeleted(id);

    /// <summary>A song was added by sync: it is no longer one the user deleted here.</summary>
    public void SongAdded(string videoId) => store.Deleted.Forget(videoId);
}

public sealed partial class SqliteLibraryStore
{
    /// <summary>For the sync engine: runs <paramref name="work"/> under the library's lock, without a transaction.</summary>
    internal Task<T> SyncReadAsync<T>(Func<LibrarySyncAccess, T> work, CancellationToken ct = default) =>
        Read(ct, () => work(new LibrarySyncAccess(this, _db)));

    /// <summary>For the sync engine: runs <paramref name="work"/> under the library's lock in one transaction.</summary>
    internal Task<T> SyncWriteAsync<T>(Func<LibrarySyncAccess, T> work, bool raiseChanged, CancellationToken ct = default) =>
        Write(ct, () => work(new LibrarySyncAccess(this, _db)), raiseChanged);

    /// <summary>Tells screens the library changed (after the sync engine applied records).</summary>
    internal void SyncRaiseChanged() => RaiseChanged();

    internal long? SyncLikedPlaylistId() => LikedIdOrNull();

    internal long SyncEnsureLikedPlaylist(DateTimeOffset createdAt) => EnsureLikedPlaylist(createdAt);

    internal void SyncPlaylistDeleted(long id)
    {
        if (RememberedLikedId == id) RememberLikedId(null);
    }
}
