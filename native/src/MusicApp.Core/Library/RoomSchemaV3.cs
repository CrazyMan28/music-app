namespace MusicApp.Core.Library;

/// <summary>
/// The old app's Room schema, version 3, copied from shared/schemas/com.crazyman28.musicapp.data.db.AppDatabase/3.json
/// (a test compares the two). Room accepts the file only when every table matches and
/// <c>room_master_table</c> holds <see cref="IdentityHash"/>.
/// </summary>
internal static class RoomSchemaV3
{
    public const int Version = 3;
    public const string IdentityHash = "14d475210d0dd93460ba920c51391b58";

    /// <summary>Every table with its CREATE statement and indices, in the order Room creates them.</summary>
    public static readonly (string Table, string CreateSql, string[] Indices)[] Tables =
    [
        ("songs",
            "CREATE TABLE IF NOT EXISTS `songs` (`id` INTEGER PRIMARY KEY AUTOINCREMENT NOT NULL, `title` TEXT NOT NULL, `artist` TEXT NOT NULL, `sourceVideoId` TEXT NOT NULL, `localUri` TEXT NOT NULL, `durationMs` INTEGER NOT NULL, `addedAt` INTEGER NOT NULL, `thumbnailUrl` TEXT, `sourceFormat` TEXT NOT NULL)",
            ["CREATE UNIQUE INDEX IF NOT EXISTS `index_songs_sourceVideoId` ON `songs` (`sourceVideoId`)"]),
        ("playlists",
            "CREATE TABLE IF NOT EXISTS `playlists` (`id` INTEGER PRIMARY KEY AUTOINCREMENT NOT NULL, `name` TEXT NOT NULL, `createdAt` INTEGER NOT NULL, `syncId` TEXT)",
            ["CREATE UNIQUE INDEX IF NOT EXISTS `index_playlists_syncId` ON `playlists` (`syncId`)"]),
        ("playlist_song_cross_ref",
            "CREATE TABLE IF NOT EXISTS `playlist_song_cross_ref` (`playlistId` INTEGER NOT NULL, `songId` INTEGER NOT NULL, `position` INTEGER NOT NULL, `addedAt` INTEGER NOT NULL, PRIMARY KEY(`playlistId`, `songId`), FOREIGN KEY(`playlistId`) REFERENCES `playlists`(`id`) ON UPDATE NO ACTION ON DELETE CASCADE , FOREIGN KEY(`songId`) REFERENCES `songs`(`id`) ON UPDATE NO ACTION ON DELETE CASCADE )",
            ["CREATE INDEX IF NOT EXISTS `index_playlist_song_cross_ref_songId` ON `playlist_song_cross_ref` (`songId`)"]),
        ("chat_sessions",
            "CREATE TABLE IF NOT EXISTS `chat_sessions` (`id` INTEGER PRIMARY KEY AUTOINCREMENT NOT NULL, `title` TEXT NOT NULL, `createdAt` INTEGER NOT NULL, `updatedAt` INTEGER NOT NULL, `syncId` TEXT)",
            ["CREATE UNIQUE INDEX IF NOT EXISTS `index_chat_sessions_syncId` ON `chat_sessions` (`syncId`)"]),
        ("chat_messages",
            "CREATE TABLE IF NOT EXISTS `chat_messages` (`id` INTEGER PRIMARY KEY AUTOINCREMENT NOT NULL, `sessionId` INTEGER NOT NULL, `role` TEXT NOT NULL, `content` TEXT NOT NULL, `toolCallsJson` TEXT, `toolCallId` TEXT, `toolName` TEXT, `createdAt` INTEGER NOT NULL, `syncId` TEXT, FOREIGN KEY(`sessionId`) REFERENCES `chat_sessions`(`id`) ON UPDATE NO ACTION ON DELETE CASCADE )",
            ["CREATE INDEX IF NOT EXISTS `index_chat_messages_sessionId` ON `chat_messages` (`sessionId`)", "CREATE UNIQUE INDEX IF NOT EXISTS `index_chat_messages_syncId` ON `chat_messages` (`syncId`)"]),
        ("labels",
            "CREATE TABLE IF NOT EXISTS `labels` (`id` INTEGER PRIMARY KEY AUTOINCREMENT NOT NULL, `name` TEXT NOT NULL, `createdAt` INTEGER NOT NULL)",
            ["CREATE UNIQUE INDEX IF NOT EXISTS `index_labels_name` ON `labels` (`name`)"]),
        ("song_labels",
            "CREATE TABLE IF NOT EXISTS `song_labels` (`songId` INTEGER NOT NULL, `labelId` INTEGER NOT NULL, `addedAt` INTEGER NOT NULL, PRIMARY KEY(`songId`, `labelId`), FOREIGN KEY(`songId`) REFERENCES `songs`(`id`) ON UPDATE NO ACTION ON DELETE CASCADE , FOREIGN KEY(`labelId`) REFERENCES `labels`(`id`) ON UPDATE NO ACTION ON DELETE CASCADE )",
            ["CREATE INDEX IF NOT EXISTS `index_song_labels_labelId` ON `song_labels` (`labelId`)", "CREATE INDEX IF NOT EXISTS `index_song_labels_songId` ON `song_labels` (`songId`)"]),
        ("sync_state",
            "CREATE TABLE IF NOT EXISTS `sync_state` (`recordType` TEXT NOT NULL, `recordKey` TEXT NOT NULL, `modifiedAt` INTEGER NOT NULL, `deviceId` TEXT NOT NULL, `deleted` INTEGER NOT NULL, `dirty` INTEGER NOT NULL, `applied` INTEGER NOT NULL, `fingerprint` TEXT NOT NULL, `pendingPayload` TEXT, PRIMARY KEY(`recordType`, `recordKey`))",
            ["CREATE INDEX IF NOT EXISTS `index_sync_state_dirty` ON `sync_state` (`dirty`)", "CREATE INDEX IF NOT EXISTS `index_sync_state_applied` ON `sync_state` (`applied`)"]),
        ("sync_meta",
            "CREATE TABLE IF NOT EXISTS `sync_meta` (`metaKey` TEXT NOT NULL, `metaValue` TEXT NOT NULL, PRIMARY KEY(`metaKey`))",
            []),
        ("sync_blob",
            "CREATE TABLE IF NOT EXISTS `sync_blob` (`videoId` TEXT NOT NULL, `ext` TEXT NOT NULL, `bytes` INTEGER NOT NULL, `lastModified` INTEGER NOT NULL, `sha256` TEXT NOT NULL, `onHub` INTEGER NOT NULL, PRIMARY KEY(`videoId`))",
            []),
    ];

    /// <summary>Columns AutoMigration(2, 3) added to existing tables (all nullable, no default).</summary>
    public static readonly (string Table, string Column, string Type)[] AddedColumns =
    [
        ("playlists", "syncId", "TEXT"),
        ("chat_sessions", "syncId", "TEXT"),
        ("chat_messages", "syncId", "TEXT"),
    ];

    public const string MasterTableSql = "CREATE TABLE IF NOT EXISTS room_master_table (id INTEGER PRIMARY KEY,identity_hash TEXT)";
    public const string MasterInsertSql = "INSERT OR REPLACE INTO room_master_table (id,identity_hash) VALUES(42, '14d475210d0dd93460ba920c51391b58')";
}
