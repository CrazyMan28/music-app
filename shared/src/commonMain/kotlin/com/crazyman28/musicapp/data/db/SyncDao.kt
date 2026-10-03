package com.crazyman28.musicapp.data.db

import androidx.room.Dao
import androidx.room.Query
import androidx.room.Upsert
import kotlinx.coroutines.flow.Flow

/**
 * Everything the sync engine needs from Room that the existing DAOs do not already offer. It lives
 * in its own DAO on purpose: the repositories and their hand-written test fakes stay untouched.
 */
@Dao
interface SyncDao {
    // ---- per-record sync state -------------------------------------------------------------

    @Query("SELECT * FROM sync_state WHERE recordType = :type")
    suspend fun statesOfType(type: String): List<SyncStateEntity>

    @Query("SELECT * FROM sync_state")
    suspend fun statesOfAllTypes(): List<SyncStateEntity>

    @Query("SELECT * FROM sync_state WHERE recordType = :type AND recordKey = :key")
    suspend fun state(type: String, key: String): SyncStateEntity?

    @Query("SELECT * FROM sync_state WHERE dirty = 1 ORDER BY modifiedAt ASC, recordType ASC, recordKey ASC LIMIT :limit")
    suspend fun dirtyStates(limit: Int): List<SyncStateEntity>

    @Query("SELECT * FROM sync_state WHERE applied = 0")
    suspend fun unappliedStates(): List<SyncStateEntity>

    @Query("SELECT COUNT(*) FROM sync_state WHERE dirty = 1")
    fun observeDirtyCount(): Flow<Int>

    @Query("SELECT COUNT(*) FROM sync_state WHERE applied = 0 AND deleted = 0")
    fun observeUnappliedCount(): Flow<Int>

    @Upsert
    suspend fun upsertStates(states: List<SyncStateEntity>)

    @Query("DELETE FROM sync_state WHERE recordType = :type AND recordKey = :key")
    suspend fun deleteState(type: String, key: String)

    /** Forget old, fully synced tombstones. */
    @Query("DELETE FROM sync_state WHERE deleted = 1 AND dirty = 0 AND modifiedAt < :before")
    suspend fun purgeTombstonesOlderThan(before: Long): Int

    /** Start over, e.g. when pairing with a different hub. */
    @Query("DELETE FROM sync_state")
    suspend fun clearStates()

    // ---- meta ---------------------------------------------------------------------------------

    @Query("SELECT metaValue FROM sync_meta WHERE metaKey = :key")
    suspend fun meta(key: String): String?

    @Upsert
    suspend fun putMeta(entry: SyncMetaEntity)

    @Query("DELETE FROM sync_meta WHERE metaKey = :key")
    suspend fun deleteMeta(key: String)

    // ---- audio hash cache ---------------------------------------------------------------------

    @Query("SELECT * FROM sync_blob WHERE videoId = :videoId")
    suspend fun blob(videoId: String): SyncBlobEntity?

    @Upsert
    suspend fun upsertBlob(blob: SyncBlobEntity)

    @Query("DELETE FROM sync_blob WHERE videoId = :videoId")
    suspend fun deleteBlob(videoId: String)

    @Query("UPDATE sync_blob SET onHub = 0")
    suspend fun markAllBlobsNotOnHub()

    // ---- whole-table reads for change detection ---------------------------------------------------

    @Query("SELECT * FROM playlist_song_cross_ref")
    suspend fun allPlaylistItems(): List<PlaylistSongCrossRef>

    @Query("SELECT * FROM song_labels")
    suspend fun allSongLabels(): List<SongLabelCrossRef>

    @Query("SELECT * FROM chat_sessions")
    suspend fun allChatSessions(): List<ChatSessionEntity>

    @Query("SELECT * FROM chat_messages")
    suspend fun allChatMessages(): List<ChatMessageEntity>

    @Query("SELECT * FROM playlist_song_cross_ref WHERE playlistId = :playlistId AND songId = :songId")
    suspend fun playlistItem(playlistId: Long, songId: Long): PlaylistSongCrossRef?

    @Query("SELECT * FROM song_labels WHERE songId = :songId AND labelId = :labelId")
    suspend fun songLabel(songId: Long, labelId: Long): SongLabelCrossRef?

    /** Forgets the state of every record of [type] whose key starts with [prefix] (used when a playlist is re-keyed). */
    @Query("DELETE FROM sync_state WHERE recordType = :type AND substr(recordKey, 1, :prefixLength) = :prefix")
    suspend fun deleteStatesWithKeyPrefix(type: String, prefix: String, prefixLength: Int)

    // ---- applying remote changes ---------------------------------------------------------------------

    @Query("SELECT * FROM playlists WHERE syncId = :syncId")
    suspend fun playlistBySyncId(syncId: String): PlaylistEntity?

    @Query("UPDATE playlists SET syncId = :syncId WHERE id = :id")
    suspend fun setPlaylistSyncId(id: Long, syncId: String)

    @Query("UPDATE songs SET title = :title, artist = :artist, durationMs = :durationMs, thumbnailUrl = :thumbnailUrl WHERE id = :id")
    suspend fun updateSongMetadata(id: Long, title: String, artist: String, durationMs: Long, thumbnailUrl: String?)

    @Query("UPDATE songs SET localUri = :localUri, sourceFormat = :sourceFormat WHERE id = :id")
    suspend fun updateSongFile(id: Long, localUri: String, sourceFormat: String)

    /** Inserts or replaces the entry (the key is playlist + song), so a remote position change applies cleanly. */
    @Upsert
    suspend fun upsertPlaylistItem(item: PlaylistSongCrossRef)

    @Query("SELECT * FROM chat_sessions WHERE syncId = :syncId")
    suspend fun chatSessionBySyncId(syncId: String): ChatSessionEntity?

    @Query("SELECT * FROM chat_messages WHERE syncId = :syncId")
    suspend fun chatMessageBySyncId(syncId: String): ChatMessageEntity?

    @Query("DELETE FROM chat_sessions WHERE syncId = :syncId")
    suspend fun deleteChatSessionBySyncId(syncId: String)

    @Query("DELETE FROM chat_messages WHERE syncId = :syncId")
    suspend fun deleteChatMessageBySyncId(syncId: String)

    // ---- cross-device identity ---------------------------------------------------------------------

    // randomblob() is evaluated per row, so every row gets its own id; the unique index would reject
    // a clash. Safe to run repeatedly: only rows still lacking an id are touched.

    @Query("UPDATE playlists SET syncId = lower(hex(randomblob(16))) WHERE syncId IS NULL")
    suspend fun backfillPlaylistSyncIds(): Int

    @Query("UPDATE chat_sessions SET syncId = lower(hex(randomblob(16))) WHERE syncId IS NULL")
    suspend fun backfillChatSessionSyncIds(): Int

    @Query("UPDATE chat_messages SET syncId = lower(hex(randomblob(16))) WHERE syncId IS NULL")
    suspend fun backfillChatMessageSyncIds(): Int
}
