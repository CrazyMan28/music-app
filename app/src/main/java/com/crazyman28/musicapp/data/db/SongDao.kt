package com.crazyman28.musicapp.data.db

import androidx.room.Dao
import androidx.room.Delete
import androidx.room.Insert
import androidx.room.OnConflictStrategy
import androidx.room.Query
import kotlinx.coroutines.flow.Flow

@Dao
interface SongDao {
    @Insert(onConflict = OnConflictStrategy.ABORT)
    suspend fun insert(song: SongEntity): Long

    @Delete
    suspend fun delete(song: SongEntity)

    @Query("SELECT * FROM songs WHERE id = :id")
    suspend fun getById(id: Long): SongEntity?

    @Query("SELECT * FROM songs ORDER BY addedAt DESC")
    fun getAll(): Flow<List<SongEntity>>

    @Query("SELECT * FROM songs WHERE sourceVideoId = :sourceVideoId LIMIT 1")
    suspend fun findBySourceVideoId(sourceVideoId: String): SongEntity?

    @Query("UPDATE songs SET durationMs = :durationMs WHERE id = :id AND durationMs <= 0")
    suspend fun updateDurationIfUnknown(id: Long, durationMs: Long)
}
