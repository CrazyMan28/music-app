using Microsoft.Data.Sqlite;

namespace MusicApp.Core.Library;

/// <summary>Optional collaborators of <see cref="SqliteLibraryStore"/>.</summary>
public sealed record LibraryStoreOptions
{
    /// <summary>Where the "Liked Songs" playlist id is remembered. Defaults to memory only.</summary>
    public ILikedPlaylistPreference? LikedPlaylist { get; init; }

    /// <summary>Clock for <c>addedAt</c>/<c>createdAt</c>. Defaults to <see cref="DateTimeOffset.UtcNow"/>.</summary>
    public Func<DateTimeOffset>? Clock { get; init; }

    /// <summary>
    /// Deletes a song's file for <see cref="SqliteLibraryStore.DeleteSongAsync"/>; defaults to
    /// <see cref="File.Delete"/>. An <see cref="IOException"/> or <see cref="UnauthorizedAccessException"/>
    /// (e.g. the file is still open) leaves the delete pending, retried at the next start.
    /// </summary>
    public Action<string>? DeleteFile { get; init; }
}

/// <summary>
/// <see cref="ILibraryStore"/> over the old PC app's Room database file (schema v3). Semantics follow
/// the Kotlin DAOs and PlaylistRepository: epoch-millisecond timestamps, <c>localUri</c> as a Java
/// <c>file:</c> URI, playlist entries appended at <c>MAX(position)+1</c>, new playlists without a
/// <c>syncId</c> (the sync engine backfills it), deletes cascading through foreign keys, and no
/// writes to the <c>sync_*</c> tables (the sync engine detects changes by comparing tables).
/// A database written by a newer app (user_version &gt; 3) is opened read-only.
/// One connection, one operation at a time, so every member is thread-safe.
/// </summary>
public sealed partial class SqliteLibraryStore : ILibraryStore, IDisposable
{
    private readonly SqliteConnection _db;
    private readonly SemaphoreSlim _gate = new(1, 1);
    private readonly ILikedPlaylistPreference _liked;
    private readonly Func<DateTimeOffset> _clock;
    private readonly Action<string> _deleteFile;
    private bool _disposed;

    private SqliteLibraryStore(SqliteConnection db, string databaseFile, bool readOnly, string? problem, int onDiskVersion, LibraryStoreOptions options)
    {
        Deleted = new DeletedSongs(Path.Combine(Path.GetDirectoryName(Path.GetFullPath(databaseFile)) ?? "", DeletedSongsFileName));
        _deleteFile = options.DeleteFile ?? File.Delete;
        _db = db;
        IsReadOnly = readOnly;
        Problem = problem;
        OnDiskVersion = onDiskVersion;
        _liked = options.LikedPlaylist ?? new InMemoryLikedPlaylist();
        _clock = options.Clock ?? (() => DateTimeOffset.UtcNow);
    }

    /// <summary>True when the file was written by a newer app version; every change then throws <see cref="InvalidOperationException"/>.</summary>
    public bool IsReadOnly { get; }

    /// <summary>Why the library is limited, in words for the user; null when all is well.</summary>
    public string? Problem { get; }

    /// <summary>The schema version the file had before it was opened (0 for a new file).</summary>
    public int OnDiskVersion { get; }

    /// <summary>Next to the database: the songs the user deleted (see <see cref="DeletedSongs"/>).</summary>
    public const string DeletedSongsFileName = "deleted-songs.json";

    internal DeletedSongs Deleted { get; }

    /// <summary>Deletes song files that were still in use when their song was deleted.</summary>
    internal void RetryPendingFileDeletes() => Deleted.RetryPendingFiles(_deleteFile);

    public event EventHandler? Changed;

    /// <summary>
    /// Opens (or creates) the database. Files at v1/v2 get Room's additive auto-migrations to v3; a
    /// missing file gets exactly the Room v3 schema; a file newer than v3 is opened read-only.
    /// Throws <see cref="SqliteException"/> when the file is not a usable SQLite database.
    /// </summary>
    public static SqliteLibraryStore Open(string databaseFile, LibraryStoreOptions? options = null)
    {
        options ??= new LibraryStoreOptions();
        var dir = Path.GetDirectoryName(Path.GetFullPath(databaseFile));
        if (!string.IsNullOrEmpty(dir)) Platform.AppPaths.CreateOwnerOnlyDirectory(dir);

        var exists = File.Exists(databaseFile);
        var version = 0;
        if (exists)
        {
            using var probe = Connect(databaseFile, SqliteOpenMode.ReadOnly);
            version = (int)ScalarLong(probe, "PRAGMA user_version");
        }

        if (version > RoomSchemaV3.Version)
        {
            var ro = Connect(databaseFile, SqliteOpenMode.ReadOnly);
            Execute(ro, "PRAGMA query_only = ON");
            return new SqliteLibraryStore(ro, databaseFile, readOnly: true,
                $"Your library was saved by a newer version of MusicApp (database version {version}). " +
                "It is shown read-only so nothing is lost: install the newest MusicApp to change it again.",
                version, options);
        }

        var db = Connect(databaseFile, SqliteOpenMode.ReadWriteCreate);
        try
        {
            Execute(db, "PRAGMA journal_mode = WAL");
            Execute(db, "PRAGMA foreign_keys = ON");
            Execute(db, "PRAGMA busy_timeout = 5000");
            if (version < RoomSchemaV3.Version || !HasRoomTables(db)) Upgrade(db);
            var store = new SqliteLibraryStore(db, databaseFile, readOnly: false, problem: null, version, options);
            // A new file (first start, or a damaged one moved aside) restarts playlist ids: an id
            // remembered for the old file would now name some other playlist.
            if (!exists) store.ForgetLikedId();
            return store;
        }
        catch
        {
            db.Dispose();
            throw;
        }
    }

    private static SqliteConnection Connect(string file, SqliteOpenMode mode)
    {
        var cs = new SqliteConnectionStringBuilder { DataSource = file, Mode = mode, Pooling = false, ForeignKeys = mode != SqliteOpenMode.ReadOnly ? true : null };
        var c = new SqliteConnection(cs.ToString());
        c.Open();
        return c;
    }

    private static bool HasRoomTables(SqliteConnection db) =>
        ScalarLong(db, "SELECT COUNT(*) FROM sqlite_master WHERE type='table' AND name='room_master_table'") == 1;

    /// <summary>What Room's AutoMigrations 1→2→3 do, idempotently: create missing tables and indices, add missing columns. Never drops.</summary>
    private static void Upgrade(SqliteConnection db)
    {
        using var tx = db.BeginTransaction();
        foreach (var (table, _, _) in RoomSchemaV3.Tables)
        {
            if (!TableExists(db, table)) continue;
            foreach (var (t, column, type) in RoomSchemaV3.AddedColumns)
            {
                if (t != table) continue;
                if (ScalarLong(db, $"SELECT COUNT(*) FROM pragma_table_info('{table}') WHERE name = '{column}'") == 0)
                    Execute(db, $"ALTER TABLE `{table}` ADD COLUMN `{column}` {type}");
            }
        }
        foreach (var (_, createSql, indices) in RoomSchemaV3.Tables)
        {
            Execute(db, createSql);
            foreach (var index in indices) Execute(db, index);
        }
        Execute(db, RoomSchemaV3.MasterTableSql);
        Execute(db, RoomSchemaV3.MasterInsertSql);
        Execute(db, $"PRAGMA user_version = {RoomSchemaV3.Version}");
        tx.Commit();
    }

    private static bool TableExists(SqliteConnection db, string table)
    {
        using var cmd = db.CreateCommand();
        cmd.CommandText = "SELECT COUNT(*) FROM sqlite_master WHERE type='table' AND name=$n";
        cmd.Parameters.AddWithValue("$n", table);
        return (long)cmd.ExecuteScalar()! == 1;
    }

    // ---- songs ----------------------------------------------------------------------------------

    private const string SongColumns = "songs.id, songs.title, songs.artist, songs.sourceVideoId, songs.localUri, songs.durationMs, songs.addedAt, songs.thumbnailUrl";

    public Task<IReadOnlyList<Song>> GetSongsAsync(CancellationToken ct = default) =>
        Read<IReadOnlyList<Song>>(ct, () => QuerySongs($"SELECT {SongColumns} FROM songs ORDER BY addedAt DESC"));

    public Task<Song?> FindByVideoIdAsync(string videoId, CancellationToken ct = default) =>
        Read(ct, () => FindByVideoId(videoId));

    /// <summary>The number of songs, without loading them.</summary>
    public Task<int> CountSongsAsync(CancellationToken ct = default) =>
        Read(ct, () => (int)ScalarLong(_db, "SELECT COUNT(*) FROM songs"));

    public Task<Song> AddSongAsync(NewSong song, CancellationToken ct = default) =>
        AddSongAtAsync(song, null, ct);

    /// <summary>Like <see cref="AddSongAsync"/>, with an explicit <c>addedAt</c> (used by recovery).</summary>
    internal async Task<Song> AddSongAtAsync(NewSong song, DateTimeOffset? addedAt, CancellationToken ct = default)
    {
        var (result, inserted) = await Write(ct, () =>
        {
            var existing = FindByVideoId(song.SourceVideoId);
            if (existing != null) return (existing, false);
            var fullPath = Path.GetFullPath(song.LocalPath);
            using var cmd = _db.CreateCommand();
            cmd.CommandText = """
                INSERT INTO songs (title, artist, sourceVideoId, localUri, durationMs, addedAt, thumbnailUrl, sourceFormat)
                VALUES ($title, $artist, $vid, $uri, $dur, $added, $thumb, $fmt)
                """;
            cmd.Parameters.AddWithValue("$title", song.Title);
            cmd.Parameters.AddWithValue("$artist", song.Artist);
            cmd.Parameters.AddWithValue("$vid", song.SourceVideoId);
            cmd.Parameters.AddWithValue("$uri", LegacyFileUri.FromPath(fullPath));
            cmd.Parameters.AddWithValue("$dur", song.DurationMs);
            cmd.Parameters.AddWithValue("$added", (addedAt ?? _clock()).ToUnixTimeMilliseconds());
            cmd.Parameters.AddWithValue("$thumb", (object?)song.ThumbnailUrl ?? DBNull.Value);
            cmd.Parameters.AddWithValue("$fmt", Path.GetExtension(fullPath).TrimStart('.').ToLowerInvariant());
            cmd.ExecuteNonQuery();
            return (FindByVideoId(song.SourceVideoId)!, true);
        }, raiseChanged: false).ConfigureAwait(false);
        if (inserted)
        {
            Deleted.Forget(result.SourceVideoId);
            RaiseChanged();
        }
        return result;
    }

    public async Task DeleteSongAsync(long songId, bool deleteFile, CancellationToken ct = default)
    {
        var song = await Write(ct, () =>
        {
            var song = QuerySongs($"SELECT {SongColumns} FROM songs WHERE id = $id", ("$id", songId)).FirstOrDefault();
            if (song == null) return null;
            // Foreign keys cascade this out of playlist_song_cross_ref and song_labels.
            Execute(_db, "DELETE FROM songs WHERE id = $id", ("$id", songId));
            return song;
        }).ConfigureAwait(false);
        if (song == null) return;
        string? pending = null;
        if (deleteFile)
        {
            // Like PlaylistRepository.deleteSongAndFile, a file that cannot be deleted (in use) never
            // fails the delete; unlike it, the file is deleted at the next start instead of staying.
            try { _deleteFile(song.LocalPath); } catch (IOException) { pending = song.LocalPath; } catch (UnauthorizedAccessException) { pending = song.LocalPath; }
        }
        Deleted.Add(song.SourceVideoId, pending);
    }

    // ---- playlists ------------------------------------------------------------------------------

    public Task<IReadOnlyList<Playlist>> GetPlaylistsAsync(CancellationToken ct = default) =>
        Read<IReadOnlyList<Playlist>>(ct, () =>
        {
            var likedId = LikedIdOrNull();
            using var cmd = _db.CreateCommand();
            cmd.CommandText = """
                SELECT p.id, p.name, p.createdAt,
                       (SELECT COUNT(*) FROM playlist_song_cross_ref r INNER JOIN songs s ON s.id = r.songId WHERE r.playlistId = p.id)
                FROM playlists p ORDER BY p.createdAt DESC
                """;
            using var r = cmd.ExecuteReader();
            var list = new List<Playlist>();
            while (r.Read())
                list.Add(new Playlist(r.GetInt64(0), r.GetString(1), DateTimeOffset.FromUnixTimeMilliseconds(r.GetInt64(2)), (int)r.GetInt64(3)));
            // PlaylistRepository.playlistSummaries: "Liked Songs" first, then newest first.
            return list.OrderByDescending(p => p.Id == likedId).ToList();
        });

    public Task<IReadOnlyList<Song>> GetPlaylistSongsAsync(long playlistId, CancellationToken ct = default) =>
        Read<IReadOnlyList<Song>>(ct, () => QuerySongs($"""
            SELECT {SongColumns} FROM songs
            INNER JOIN playlist_song_cross_ref ON songs.id = playlist_song_cross_ref.songId
            WHERE playlist_song_cross_ref.playlistId = $p
            ORDER BY playlist_song_cross_ref.position ASC, playlist_song_cross_ref.addedAt ASC, songs.sourceVideoId ASC
            """, ("$p", playlistId)));

    public Task<Playlist> CreatePlaylistAsync(string name, CancellationToken ct = default) =>
        Write(ct, () => InsertPlaylist(name, _clock()));

    /// <summary>The oldest playlist called <paramref name="name"/>, or a new one (PlaylistRepository.findOrCreatePlaylist).</summary>
    internal Task<long> FindOrCreatePlaylistAsync(string name, DateTimeOffset createdAt, CancellationToken ct = default) =>
        Write(ct, () => name == Playlist.LikedName ? EnsureLikedPlaylist(createdAt) : FindPlaylistByName(name) ?? InsertPlaylist(name, createdAt).Id);

    /// <summary>The oldest playlist called <paramref name="name"/>, or null.</summary>
    internal Task<long?> FindPlaylistAsync(string name, CancellationToken ct = default) =>
        Read(ct, () => name == Playlist.LikedName ? LikedIdOrNull() : FindPlaylistByName(name));

    public Task RenamePlaylistAsync(long playlistId, string name, CancellationToken ct = default) =>
        Write(ct, () => Execute(_db, "UPDATE playlists SET name = $n WHERE id = $id", ("$n", name), ("$id", playlistId)));

    public Task DeletePlaylistAsync(long playlistId, CancellationToken ct = default) =>
        Write(ct, () =>
        {
            Execute(_db, "DELETE FROM playlists WHERE id = $id", ("$id", playlistId));
            if (RememberedLikedId == playlistId) RememberLikedId(null);
            return true;
        });

    public Task AddToPlaylistAsync(long playlistId, long songId, CancellationToken ct = default) =>
        Write(ct, () => AddToPlaylist(playlistId, songId));

    public Task RemoveFromPlaylistAsync(long playlistId, long songId, CancellationToken ct = default) =>
        Write(ct, () => Execute(_db, "DELETE FROM playlist_song_cross_ref WHERE playlistId = $p AND songId = $s", ("$p", playlistId), ("$s", songId)));

    // ---- liked songs ----------------------------------------------------------------------------

    public Task<bool> IsLikedAsync(long songId, CancellationToken ct = default) =>
        Read(ct, () => LikedIdOrNull() is { } id && IsInPlaylist(id, songId));

    public Task<bool> ToggleLikeAsync(long songId, CancellationToken ct = default) =>
        Write(ct, () =>
        {
            var id = EnsureLikedPlaylist(_clock());
            var liked = IsInPlaylist(id, songId);
            if (liked) Execute(_db, "DELETE FROM playlist_song_cross_ref WHERE playlistId = $p AND songId = $s", ("$p", id), ("$s", songId));
            else AddToPlaylist(id, songId);
            return !liked;
        });

    /// <summary>
    /// The remembered "Liked Songs" id when that playlist still exists and is still called "Liked
    /// Songs"; otherwise the oldest playlist with that name (the old app kept the id in Java
    /// preferences, which the native app may not see), which is then remembered. The name check
    /// matters: after a damaged database is replaced, ids restart and the remembered id may name a
    /// different playlist.
    /// </summary>
    private long? LikedIdOrNull()
    {
        var remembered = RememberedLikedId;
        if (remembered is { } id && PlaylistName(id) == Playlist.LikedName) return id;
        var byName = FindPlaylistByName(Playlist.LikedName);
        if (byName != remembered && !IsReadOnly) RememberLikedId(byName);
        return byName;
    }

    // The id is saved outside the database, so it is only handed to the preference once the
    // transaction that made it true has committed: a rolled-back insert would otherwise leave an id
    // behind that SQLite hands out again to the next playlist.
    private bool _likedIdPending;
    private long? _pendingLikedId;

    private long? RememberedLikedId => _likedIdPending ? _pendingLikedId : _liked.LikedPlaylistId;

    private void RememberLikedId(long? id)
    {
        _likedIdPending = true;
        _pendingLikedId = id;
    }

    private void SavePendingLikedId()
    {
        if (!_likedIdPending) return;
        _likedIdPending = false;
        // The library change has committed: a preference that cannot be saved must not fail it. The
        // id is found again by name next time.
        try { _liked.LikedPlaylistId = _pendingLikedId; } catch (IOException) { } catch (UnauthorizedAccessException) { }
    }

    private void DropPendingLikedId() => _likedIdPending = false;

    private void ForgetLikedId()
    {
        if (_liked.LikedPlaylistId != null) _liked.LikedPlaylistId = null;
    }

    private long EnsureLikedPlaylist(DateTimeOffset createdAt)
    {
        if (LikedIdOrNull() is { } id) return id;
        var created = InsertPlaylist(Playlist.LikedName, createdAt).Id;
        RememberLikedId(created);
        return created;
    }

    // ---- helpers ----------------------------------------------------------------------------------

    private Playlist InsertPlaylist(string name, DateTimeOffset createdAt)
    {
        var ms = createdAt.ToUnixTimeMilliseconds();
        using var cmd = _db.CreateCommand();
        // syncId stays NULL: the sync engine assigns it (SyncDao.backfillPlaylistSyncIds), as in the old app.
        cmd.CommandText = "INSERT INTO playlists (name, createdAt) VALUES ($n, $c); SELECT last_insert_rowid();";
        cmd.Parameters.AddWithValue("$n", name);
        cmd.Parameters.AddWithValue("$c", ms);
        var id = (long)cmd.ExecuteScalar()!;
        return new Playlist(id, name, DateTimeOffset.FromUnixTimeMilliseconds(ms), 0);
    }

    private bool AddToPlaylist(long playlistId, long songId)
    {
        // PlaylistSongCrossRefDao.nextPosition + addSongToPlaylist(OnConflictStrategy.IGNORE).
        Execute(_db, """
            INSERT OR IGNORE INTO playlist_song_cross_ref (playlistId, songId, position, addedAt)
            VALUES ($p, $s, (SELECT COALESCE(MAX(position), -1) + 1 FROM playlist_song_cross_ref WHERE playlistId = $p), $a)
            """, ("$p", playlistId), ("$s", songId), ("$a", _clock().ToUnixTimeMilliseconds()));
        return true;
    }

    private bool IsInPlaylist(long playlistId, long songId) =>
        ScalarLong(_db, "SELECT EXISTS(SELECT 1 FROM playlist_song_cross_ref WHERE playlistId = $p AND songId = $s)", ("$p", playlistId), ("$s", songId)) == 1;

    private string? PlaylistName(long id)
    {
        using var cmd = _db.CreateCommand();
        cmd.CommandText = "SELECT name FROM playlists WHERE id = $id";
        cmd.Parameters.AddWithValue("$id", id);
        return cmd.ExecuteScalar() as string;
    }

    private long? FindPlaylistByName(string name)
    {
        using var cmd = _db.CreateCommand();
        cmd.CommandText = "SELECT id FROM playlists WHERE name = $n ORDER BY createdAt ASC LIMIT 1";
        cmd.Parameters.AddWithValue("$n", name);
        return cmd.ExecuteScalar() is long id ? id : null;
    }

    private Song? FindByVideoId(string videoId) =>
        QuerySongs($"SELECT {SongColumns} FROM songs WHERE sourceVideoId = $v LIMIT 1", ("$v", videoId)).FirstOrDefault();

    private List<Song> QuerySongs(string sql, params (string Name, object Value)[] args)
    {
        using var cmd = _db.CreateCommand();
        cmd.CommandText = sql;
        foreach (var (n, v) in args) cmd.Parameters.AddWithValue(n, v);
        using var r = cmd.ExecuteReader();
        var list = new List<Song>();
        while (r.Read())
        {
            list.Add(new Song(
                r.GetInt64(0), r.GetString(1), r.GetString(2), r.GetString(3),
                LegacyFileUri.ToPath(r.GetString(4)), r.GetInt64(5),
                DateTimeOffset.FromUnixTimeMilliseconds(r.GetInt64(6)),
                r.IsDBNull(7) ? null : r.GetString(7)));
        }
        return list;
    }

    private static void Execute(SqliteConnection db, string sql, params (string Name, object Value)[] args)
    {
        using var cmd = db.CreateCommand();
        cmd.CommandText = sql;
        foreach (var (n, v) in args) cmd.Parameters.AddWithValue(n, v);
        cmd.ExecuteNonQuery();
    }

    private static long ScalarLong(SqliteConnection db, string sql, params (string Name, object Value)[] args)
    {
        using var cmd = db.CreateCommand();
        cmd.CommandText = sql;
        foreach (var (n, v) in args) cmd.Parameters.AddWithValue(n, v);
        return Convert.ToInt64(cmd.ExecuteScalar(), System.Globalization.CultureInfo.InvariantCulture);
    }

    private async Task<T> Read<T>(CancellationToken ct, Func<T> work)
    {
        await _gate.WaitAsync(ct).ConfigureAwait(false);
        try
        {
            ObjectDisposedException.ThrowIf(_disposed, this);
            var result = work();
            SavePendingLikedId();
            return result;
        }
        finally
        {
            DropPendingLikedId();
            _gate.Release();
        }
    }

    private Task Write(CancellationToken ct, Action work) => Write(ct, () => { work(); return true; });

    private async Task<T> Write<T>(CancellationToken ct, Func<T> work, bool raiseChanged = true)
    {
        if (IsReadOnly) throw new InvalidOperationException(Problem);
        await _gate.WaitAsync(ct).ConfigureAwait(false);
        T result;
        try
        {
            ObjectDisposedException.ThrowIf(_disposed, this);
            using var tx = _db.BeginTransaction();
            result = work();
            tx.Commit();
            SavePendingLikedId();
        }
        finally
        {
            DropPendingLikedId();
            _gate.Release();
        }
        if (raiseChanged) RaiseChanged();
        return result;
    }

    private void RaiseChanged() => Changed?.Invoke(this, EventArgs.Empty);

    public void Dispose()
    {
        _gate.Wait();
        try
        {
            if (_disposed) return;
            _disposed = true;
            _db.Dispose();
        }
        finally
        {
            _gate.Release();
        }
    }
}
