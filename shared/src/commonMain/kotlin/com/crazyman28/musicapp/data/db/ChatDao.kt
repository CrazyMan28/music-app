package com.crazyman28.musicapp.data.db

import androidx.room.Dao
import androidx.room.Insert
import androidx.room.Query
import kotlinx.coroutines.flow.Flow

@Dao
interface ChatSessionDao {
    @Insert
    suspend fun insert(session: ChatSessionEntity): Long

    @Query("UPDATE chat_sessions SET title = :title, updatedAt = :updatedAt WHERE id = :id")
    suspend fun updateTitle(id: Long, title: String, updatedAt: Long)

    @Query("UPDATE chat_sessions SET updatedAt = :updatedAt WHERE id = :id")
    suspend fun touch(id: Long, updatedAt: Long)

    @Query("DELETE FROM chat_sessions WHERE id = :id")
    suspend fun delete(id: Long)

    @Query("SELECT * FROM chat_sessions ORDER BY updatedAt DESC")
    fun observeAll(): Flow<List<ChatSessionEntity>>

    @Query("SELECT * FROM chat_sessions WHERE id = :id")
    fun observeById(id: Long): Flow<ChatSessionEntity?>

    @Query("SELECT * FROM chat_sessions WHERE id = :id")
    suspend fun findById(id: Long): ChatSessionEntity?
}

@Dao
interface ChatMessageDao {
    @Insert
    suspend fun insert(message: ChatMessageEntity): Long

    @Query("SELECT * FROM chat_messages WHERE sessionId = :sessionId ORDER BY createdAt ASC, id ASC")
    fun observeForSession(sessionId: Long): Flow<List<ChatMessageEntity>>

    @Query("SELECT * FROM chat_messages WHERE sessionId = :sessionId ORDER BY createdAt ASC, id ASC")
    suspend fun listForSession(sessionId: Long): List<ChatMessageEntity>

    @Query("DELETE FROM chat_messages WHERE sessionId = :sessionId")
    suspend fun deleteForSession(sessionId: Long)

    @Query("DELETE FROM chat_messages WHERE id = :id")
    suspend fun deleteById(id: Long)

    @Query("DELETE FROM chat_messages WHERE sessionId = :sessionId AND id >= :fromId")
    suspend fun deleteFromId(sessionId: Long, fromId: Long)
}

@Dao
interface LabelDao {
    @Insert
    suspend fun insert(label: LabelEntity): Long

    @Query("SELECT * FROM labels ORDER BY name COLLATE NOCASE ASC")
    fun observeAll(): Flow<List<LabelEntity>>

    @Query("SELECT * FROM labels ORDER BY name COLLATE NOCASE ASC")
    suspend fun getAll(): List<LabelEntity>

    @Query("SELECT * FROM labels WHERE name = :name COLLATE NOCASE LIMIT 1")
    suspend fun findByName(name: String): LabelEntity?

    @Query("SELECT * FROM labels WHERE id = :id")
    suspend fun findById(id: Long): LabelEntity?

    @Query("DELETE FROM labels WHERE id = :id")
    suspend fun delete(id: Long)

    @Query(
        """
        SELECT labels.* FROM labels
        INNER JOIN song_labels ON song_labels.labelId = labels.id
        WHERE song_labels.songId = :songId
        ORDER BY labels.name COLLATE NOCASE ASC
        """,
    )
    suspend fun labelsForSong(songId: Long): List<LabelEntity>

    @Insert(onConflict = androidx.room.OnConflictStrategy.IGNORE)
    suspend fun addSongLabel(crossRef: SongLabelCrossRef)

    @Query("DELETE FROM song_labels WHERE songId = :songId AND labelId = :labelId")
    suspend fun removeSongLabel(songId: Long, labelId: Long)

    @Query("SELECT songId FROM song_labels WHERE labelId = :labelId")
    suspend fun songIdsForLabel(labelId: Long): List<Long>

    @Query(
        """
        SELECT EXISTS(
            SELECT 1 FROM song_labels WHERE songId = :songId AND labelId = :labelId
        )
        """,
    )
    suspend fun isLabeled(songId: Long, labelId: Long): Boolean
}
