using System.Globalization;
using Microsoft.Data.Sqlite;

namespace MusicApp.Core.Sync.Engine;

internal sealed record SyncStateRow(
    string RecordType, string RecordKey, long ModifiedAt, string DeviceId, bool Deleted, bool Dirty, bool Applied, string Fingerprint, string? PendingPayload = null)
{
    public RecordId Id => new(RecordType, RecordKey);
}

internal sealed record SongRow(long Id, string Title, string Artist, string VideoId, string LocalUri, long DurationMs, long AddedAt, string? ThumbnailUrl, string SourceFormat);
internal sealed record PlaylistRow(long Id, string Name, long CreatedAt, string? SyncId);
internal sealed record PlaylistItemRow(long PlaylistId, long SongId, int Position, long AddedAt);
internal sealed record LabelRow(long Id, string Name, long CreatedAt);
internal sealed record SongLabelRow(long SongId, long LabelId, long AddedAt);
internal sealed record ChatSessionRow(long Id, string Title, long CreatedAt, long UpdatedAt, string? SyncId);
internal sealed record ChatMessageRow(long Id, long SessionId, string Role, string Content, string? ToolCallsJson, string? ToolCallId, string? ToolName, long CreatedAt, string? SyncId);
internal sealed record BlobRow(string VideoId, string Ext, long Bytes, long LastModified, string Sha256, bool OnHub);

/// <summary>Identifies one synced record.</summary>
internal readonly record struct RecordId(string Type, string Key);

/// <summary>
/// The SQL the sync engine runs on the library database (SyncDao.kt plus the parts of the other Room
/// DAOs it uses), with the same statements and semantics. Callers hold the library's lock.
/// </summary>
internal static class SyncDao
{
    private const string StateColumns = "recordType, recordKey, modifiedAt, deviceId, deleted, dirty, applied, fingerprint, pendingPayload";
    private const string SongColumns = "id, title, artist, sourceVideoId, localUri, durationMs, addedAt, thumbnailUrl, sourceFormat";
    private const string SessionColumns = "id, title, createdAt, updatedAt, syncId";
    private const string MessageColumns = "id, sessionId, role, content, toolCallsJson, toolCallId, toolName, createdAt, syncId";

    // ---- sync_state --------------------------------------------------------------------------------

    public static List<SyncStateRow> AllStates(this SqliteConnection db) => db.Query($"SELECT {StateColumns} FROM sync_state", State);

    public static SyncStateRow? State(this SqliteConnection db, string type, string key) =>
        db.Query($"SELECT {StateColumns} FROM sync_state WHERE recordType = $t AND recordKey = $k", State, ("$t", type), ("$k", key)).FirstOrDefault();

    public static List<SyncStateRow> DirtyStates(this SqliteConnection db, int limit) =>
        db.Query($"SELECT {StateColumns} FROM sync_state WHERE dirty = 1 ORDER BY modifiedAt ASC, recordType ASC, recordKey ASC LIMIT $l", State, ("$l", limit));

    public static List<SyncStateRow> UnappliedStates(this SqliteConnection db) => db.Query($"SELECT {StateColumns} FROM sync_state WHERE applied = 0", State);

    public static void UpsertStates(this SqliteConnection db, IEnumerable<SyncStateRow> states)
    {
        foreach (var s in states)
        {
            db.Exec($"""
                INSERT INTO sync_state ({StateColumns}) VALUES ($t, $k, $m, $d, $x, $y, $a, $f, $p)
                ON CONFLICT(recordType, recordKey) DO UPDATE SET modifiedAt = excluded.modifiedAt, deviceId = excluded.deviceId,
                    deleted = excluded.deleted, dirty = excluded.dirty, applied = excluded.applied, fingerprint = excluded.fingerprint,
                    pendingPayload = excluded.pendingPayload
                """,
                ("$t", s.RecordType), ("$k", s.RecordKey), ("$m", s.ModifiedAt), ("$d", s.DeviceId), ("$x", s.Deleted ? 1 : 0),
                ("$y", s.Dirty ? 1 : 0), ("$a", s.Applied ? 1 : 0), ("$f", s.Fingerprint), ("$p", s.PendingPayload));
        }
    }

    public static void DeleteState(this SqliteConnection db, string type, string key) =>
        db.Exec("DELETE FROM sync_state WHERE recordType = $t AND recordKey = $k", ("$t", type), ("$k", key));

    public static void ClearStates(this SqliteConnection db) => db.Exec("DELETE FROM sync_state");

    public static void DeleteStatesWithKeyPrefix(this SqliteConnection db, string type, string prefix) =>
        db.Exec("DELETE FROM sync_state WHERE recordType = $t AND substr(recordKey, 1, $n) = $p", ("$t", type), ("$p", prefix), ("$n", prefix.Length));

    // ---- sync_meta and sync_blob ----------------------------------------------------------------------

    public static string? Meta(this SqliteConnection db, string key) => db.Scalar("SELECT metaValue FROM sync_meta WHERE metaKey = $k", ("$k", key)) as string;

    public static void PutMeta(this SqliteConnection db, string key, string value) =>
        db.Exec("INSERT INTO sync_meta (metaKey, metaValue) VALUES ($k, $v) ON CONFLICT(metaKey) DO UPDATE SET metaValue = excluded.metaValue", ("$k", key), ("$v", value));

    public static void DeleteMeta(this SqliteConnection db, string key) => db.Exec("DELETE FROM sync_meta WHERE metaKey = $k", ("$k", key));

    public static BlobRow? Blob(this SqliteConnection db, string videoId) =>
        db.Query("SELECT videoId, ext, bytes, lastModified, sha256, onHub FROM sync_blob WHERE videoId = $v",
            r => new BlobRow(r.GetString(0), r.GetString(1), r.GetInt64(2), r.GetInt64(3), r.GetString(4), r.GetInt64(5) == 1), ("$v", videoId)).FirstOrDefault();

    public static void UpsertBlob(this SqliteConnection db, BlobRow b) =>
        db.Exec("""
            INSERT INTO sync_blob (videoId, ext, bytes, lastModified, sha256, onHub) VALUES ($v, $e, $b, $m, $s, $o)
            ON CONFLICT(videoId) DO UPDATE SET ext = excluded.ext, bytes = excluded.bytes, lastModified = excluded.lastModified, sha256 = excluded.sha256, onHub = excluded.onHub
            """, ("$v", b.VideoId), ("$e", b.Ext), ("$b", b.Bytes), ("$m", b.LastModified), ("$s", b.Sha256), ("$o", b.OnHub ? 1 : 0));

    public static void DeleteBlob(this SqliteConnection db, string videoId) => db.Exec("DELETE FROM sync_blob WHERE videoId = $v", ("$v", videoId));

    public static void MarkAllBlobsNotOnHub(this SqliteConnection db) => db.Exec("UPDATE sync_blob SET onHub = 0");

    // ---- cross-device identity (randomblob() runs per row) ------------------------------------------------

    public static void BackfillSyncIds(this SqliteConnection db)
    {
        db.Exec("UPDATE playlists SET syncId = lower(hex(randomblob(16))) WHERE syncId IS NULL");
        db.Exec("UPDATE chat_sessions SET syncId = lower(hex(randomblob(16))) WHERE syncId IS NULL");
        db.Exec("UPDATE chat_messages SET syncId = lower(hex(randomblob(16))) WHERE syncId IS NULL");
    }

    // ---- songs ---------------------------------------------------------------------------------------------

    public static List<SongRow> AllSongs(this SqliteConnection db) => db.Query($"SELECT {SongColumns} FROM songs ORDER BY id ASC", Song);

    public static SongRow? SongByVideoId(this SqliteConnection db, string videoId) =>
        db.Query($"SELECT {SongColumns} FROM songs WHERE sourceVideoId = $v LIMIT 1", Song, ("$v", videoId)).FirstOrDefault();

    public static void InsertSong(this SqliteConnection db, string title, string artist, string videoId, string localUri, long durationMs, long addedAt, string? thumbnailUrl, string sourceFormat) =>
        db.Exec("""
            INSERT INTO songs (title, artist, sourceVideoId, localUri, durationMs, addedAt, thumbnailUrl, sourceFormat)
            VALUES ($t, $a, $v, $u, $d, $added, $th, $f)
            """, ("$t", title), ("$a", artist), ("$v", videoId), ("$u", localUri), ("$d", durationMs), ("$added", addedAt), ("$th", thumbnailUrl), ("$f", sourceFormat));

    public static void UpdateSongMetadata(this SqliteConnection db, long id, string title, string artist, long durationMs, string? thumbnailUrl) =>
        db.Exec("UPDATE songs SET title = $t, artist = $a, durationMs = $d, thumbnailUrl = $th WHERE id = $id",
            ("$t", title), ("$a", artist), ("$d", durationMs), ("$th", thumbnailUrl), ("$id", id));

    public static void UpdateSongFile(this SqliteConnection db, long id, string localUri, string sourceFormat) =>
        db.Exec("UPDATE songs SET localUri = $u, sourceFormat = $f WHERE id = $id", ("$u", localUri), ("$f", sourceFormat), ("$id", id));

    // ---- playlists ------------------------------------------------------------------------------------------

    public static List<PlaylistRow> AllPlaylists(this SqliteConnection db) => db.Query("SELECT id, name, createdAt, syncId FROM playlists ORDER BY id ASC", Playlist);

    public static PlaylistRow? PlaylistById(this SqliteConnection db, long id) =>
        db.Query("SELECT id, name, createdAt, syncId FROM playlists WHERE id = $id", Playlist, ("$id", id)).FirstOrDefault();

    public static PlaylistRow? PlaylistBySyncId(this SqliteConnection db, string syncId) =>
        db.Query("SELECT id, name, createdAt, syncId FROM playlists WHERE syncId = $s", Playlist, ("$s", syncId)).FirstOrDefault();

    public static void InsertPlaylist(this SqliteConnection db, string name, long createdAt, string? syncId) =>
        db.Exec("INSERT INTO playlists (name, createdAt, syncId) VALUES ($n, $c, $s)", ("$n", name), ("$c", createdAt), ("$s", syncId));

    public static void RenamePlaylist(this SqliteConnection db, long id, string name) => db.Exec("UPDATE playlists SET name = $n WHERE id = $id", ("$n", name), ("$id", id));

    public static void SetPlaylistSyncId(this SqliteConnection db, long id, string syncId) => db.Exec("UPDATE playlists SET syncId = $s WHERE id = $id", ("$s", syncId), ("$id", id));

    public static void DeletePlaylist(this SqliteConnection db, long id) => db.Exec("DELETE FROM playlists WHERE id = $id", ("$id", id));

    public static List<PlaylistItemRow> AllPlaylistItems(this SqliteConnection db) =>
        db.Query("SELECT playlistId, songId, position, addedAt FROM playlist_song_cross_ref", Item);

    public static PlaylistItemRow? PlaylistItem(this SqliteConnection db, long playlistId, long songId) =>
        db.Query("SELECT playlistId, songId, position, addedAt FROM playlist_song_cross_ref WHERE playlistId = $p AND songId = $s", Item, ("$p", playlistId), ("$s", songId)).FirstOrDefault();

    public static void UpsertPlaylistItem(this SqliteConnection db, PlaylistItemRow i) =>
        db.Exec("""
            INSERT INTO playlist_song_cross_ref (playlistId, songId, position, addedAt) VALUES ($p, $s, $pos, $a)
            ON CONFLICT(playlistId, songId) DO UPDATE SET position = excluded.position, addedAt = excluded.addedAt
            """, ("$p", i.PlaylistId), ("$s", i.SongId), ("$pos", i.Position), ("$a", i.AddedAt));

    public static void RemoveSongFromPlaylist(this SqliteConnection db, long playlistId, long songId) =>
        db.Exec("DELETE FROM playlist_song_cross_ref WHERE playlistId = $p AND songId = $s", ("$p", playlistId), ("$s", songId));

    // ---- labels ---------------------------------------------------------------------------------------------

    public static List<LabelRow> AllLabels(this SqliteConnection db) => db.Query("SELECT id, name, createdAt FROM labels ORDER BY name COLLATE NOCASE ASC", Label);

    public static LabelRow? LabelByName(this SqliteConnection db, string name) =>
        db.Query("SELECT id, name, createdAt FROM labels WHERE name = $n COLLATE NOCASE LIMIT 1", Label, ("$n", name)).FirstOrDefault();

    public static void InsertLabel(this SqliteConnection db, string name, long createdAt) => db.Exec("INSERT INTO labels (name, createdAt) VALUES ($n, $c)", ("$n", name), ("$c", createdAt));

    public static void DeleteLabel(this SqliteConnection db, long id) => db.Exec("DELETE FROM labels WHERE id = $id", ("$id", id));

    public static List<SongLabelRow> AllSongLabels(this SqliteConnection db) => db.Query("SELECT songId, labelId, addedAt FROM song_labels", SongLabel);

    public static SongLabelRow? SongLabel(this SqliteConnection db, long songId, long labelId) =>
        db.Query("SELECT songId, labelId, addedAt FROM song_labels WHERE songId = $s AND labelId = $l", SongLabel, ("$s", songId), ("$l", labelId)).FirstOrDefault();

    public static void AddSongLabel(this SqliteConnection db, long songId, long labelId, long addedAt) =>
        db.Exec("INSERT OR IGNORE INTO song_labels (songId, labelId, addedAt) VALUES ($s, $l, $a)", ("$s", songId), ("$l", labelId), ("$a", addedAt));

    public static void RemoveSongLabel(this SqliteConnection db, long songId, long labelId) =>
        db.Exec("DELETE FROM song_labels WHERE songId = $s AND labelId = $l", ("$s", songId), ("$l", labelId));

    // ---- chats ----------------------------------------------------------------------------------------------

    public static List<ChatSessionRow> AllChatSessions(this SqliteConnection db) => db.Query($"SELECT {SessionColumns} FROM chat_sessions", Session);

    public static ChatSessionRow? ChatSessionById(this SqliteConnection db, long id) =>
        db.Query($"SELECT {SessionColumns} FROM chat_sessions WHERE id = $id", Session, ("$id", id)).FirstOrDefault();

    public static ChatSessionRow? ChatSessionBySyncId(this SqliteConnection db, string syncId) =>
        db.Query($"SELECT {SessionColumns} FROM chat_sessions WHERE syncId = $s", Session, ("$s", syncId)).FirstOrDefault();

    public static void InsertChatSession(this SqliteConnection db, string title, long createdAt, long updatedAt, string syncId) =>
        db.Exec("INSERT INTO chat_sessions (title, createdAt, updatedAt, syncId) VALUES ($t, $c, $u, $s)", ("$t", title), ("$c", createdAt), ("$u", updatedAt), ("$s", syncId));

    public static void UpdateChatSessionTitle(this SqliteConnection db, long id, string title, long updatedAt) =>
        db.Exec("UPDATE chat_sessions SET title = $t, updatedAt = $u WHERE id = $id", ("$t", title), ("$u", updatedAt), ("$id", id));

    public static void DeleteChatSessionBySyncId(this SqliteConnection db, string syncId) => db.Exec("DELETE FROM chat_sessions WHERE syncId = $s", ("$s", syncId));

    public static List<ChatMessageRow> AllChatMessages(this SqliteConnection db) => db.Query($"SELECT {MessageColumns} FROM chat_messages", Message);

    public static ChatMessageRow? ChatMessageBySyncId(this SqliteConnection db, string syncId) =>
        db.Query($"SELECT {MessageColumns} FROM chat_messages WHERE syncId = $s", Message, ("$s", syncId)).FirstOrDefault();

    public static void InsertChatMessage(this SqliteConnection db, long sessionId, string role, string content, string? toolCallsJson, string? toolCallId, string? toolName, long createdAt, string syncId) =>
        db.Exec("""
            INSERT INTO chat_messages (sessionId, role, content, toolCallsJson, toolCallId, toolName, createdAt, syncId)
            VALUES ($s, $r, $c, $tj, $ti, $tn, $at, $sid)
            """, ("$s", sessionId), ("$r", role), ("$c", content), ("$tj", toolCallsJson), ("$ti", toolCallId), ("$tn", toolName), ("$at", createdAt), ("$sid", syncId));

    public static void DeleteChatMessageBySyncId(this SqliteConnection db, string syncId) => db.Exec("DELETE FROM chat_messages WHERE syncId = $s", ("$s", syncId));

    // ---- plumbing --------------------------------------------------------------------------------------------

    private static SyncStateRow State(SqliteDataReader r) => new(
        r.GetString(0), r.GetString(1), r.GetInt64(2), r.GetString(3), r.GetInt64(4) == 1, r.GetInt64(5) == 1, r.GetInt64(6) == 1, r.GetString(7), r.IsDBNull(8) ? null : r.GetString(8));

    private static SongRow Song(SqliteDataReader r) => new(
        r.GetInt64(0), r.GetString(1), r.GetString(2), r.GetString(3), r.GetString(4), r.GetInt64(5), r.GetInt64(6), r.IsDBNull(7) ? null : r.GetString(7), r.GetString(8));

    private static PlaylistRow Playlist(SqliteDataReader r) => new(r.GetInt64(0), r.GetString(1), r.GetInt64(2), r.IsDBNull(3) ? null : r.GetString(3));
    private static PlaylistItemRow Item(SqliteDataReader r) => new(r.GetInt64(0), r.GetInt64(1), (int)r.GetInt64(2), r.GetInt64(3));
    private static LabelRow Label(SqliteDataReader r) => new(r.GetInt64(0), r.GetString(1), r.GetInt64(2));
    private static SongLabelRow SongLabel(SqliteDataReader r) => new(r.GetInt64(0), r.GetInt64(1), r.GetInt64(2));
    private static ChatSessionRow Session(SqliteDataReader r) => new(r.GetInt64(0), r.GetString(1), r.GetInt64(2), r.GetInt64(3), r.IsDBNull(4) ? null : r.GetString(4));

    private static ChatMessageRow Message(SqliteDataReader r) => new(
        r.GetInt64(0), r.GetInt64(1), r.GetString(2), r.GetString(3), r.IsDBNull(4) ? null : r.GetString(4), r.IsDBNull(5) ? null : r.GetString(5),
        r.IsDBNull(6) ? null : r.GetString(6), r.GetInt64(7), r.IsDBNull(8) ? null : r.GetString(8));

    private static SqliteCommand Command(SqliteConnection db, string sql, (string Name, object? Value)[] args)
    {
        var cmd = db.CreateCommand();
        cmd.CommandText = sql;
        foreach (var (n, v) in args) cmd.Parameters.AddWithValue(n, v ?? DBNull.Value);
        return cmd;
    }

    private static List<T> Query<T>(this SqliteConnection db, string sql, Func<SqliteDataReader, T> map, params (string, object?)[] args)
    {
        using var cmd = Command(db, sql, args);
        using var r = cmd.ExecuteReader();
        var list = new List<T>();
        while (r.Read()) list.Add(map(r));
        return list;
    }

    private static int Exec(this SqliteConnection db, string sql, params (string, object?)[] args)
    {
        using var cmd = Command(db, sql, args);
        return cmd.ExecuteNonQuery();
    }

    private static object? Scalar(this SqliteConnection db, string sql, params (string, object?)[] args)
    {
        using var cmd = Command(db, sql, args);
        return cmd.ExecuteScalar();
    }

    internal static string Invariant(long value) => value.ToString(CultureInfo.InvariantCulture);
}
