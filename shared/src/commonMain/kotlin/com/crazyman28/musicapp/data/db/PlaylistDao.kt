package com.crazyman28.musicapp.data.db

import androidx.room.Dao
import androidx.room.Insert
import androidx.room.Query
import kotlinx.coroutines.flow.Flow

@Dao
interface PlaylistDao {
    @Insert
    suspend fun insert(playlist: PlaylistEntity): Long

    @Query("UPDATE playlists SET name = :name WHERE id = :id")
    suspend fun rename(id: Long, name: String)

    @Query("DELETE FROM playlists WHERE id = :id")
    suspend fun delete(id: Long)

    @Query("SELECT * FROM playlists ORDER BY createdAt DESC")
    fun getAllPlaylists(): Flow<List<PlaylistEntity>>

    @Query("SELECT * FROM playlists ORDER BY createdAt DESC")
    suspend fun getAllOnce(): List<PlaylistEntity>

    @Query(
        """
        SELECT * FROM playlists
        WHERE name LIKE '%' || :query || '%' COLLATE NOCASE
        ORDER BY createdAt DESC
        LIMIT :limit
        """,
    )
    suspend fun search(query: String, limit: Int = 40): List<PlaylistEntity>

    @Query("SELECT * FROM playlists WHERE name = :name ORDER BY createdAt ASC LIMIT 1")
    suspend fun findByName(name: String): PlaylistEntity?

    @Query("SELECT * FROM playlists WHERE id = :id")
    fun getPlaylistById(id: Long): Flow<PlaylistEntity?>

    @Query("SELECT * FROM playlists WHERE id = :id")
    suspend fun findById(id: Long): PlaylistEntity?
}
