package com.crazyman28.musicapp.data.db

import androidx.room.Dao
import androidx.room.Insert
import androidx.room.OnConflictStrategy
import androidx.room.Query
import kotlinx.coroutines.flow.Flow

@Dao
interface PlaylistSongCrossRefDao {
    @Insert(onConflict = OnConflictStrategy.IGNORE)
    suspend fun addSongToPlaylist(ref: PlaylistSongCrossRef)

    @Query("DELETE FROM playlist_song_cross_ref WHERE playlistId = :playlistId AND songId = :songId")
    suspend fun removeSongFromPlaylist(playlistId: Long, songId: Long)

    @Query(
        """
        SELECT songs.* FROM songs
        INNER JOIN playlist_song_cross_ref ON songs.id = playlist_song_cross_ref.songId
        WHERE playlist_song_cross_ref.playlistId = :playlistId
        ORDER BY playlist_song_cross_ref.position ASC,
                 playlist_song_cross_ref.addedAt ASC,
                 songs.sourceVideoId ASC
        """,
    )
    fun getSongsForPlaylist(playlistId: Long): Flow<List<SongEntity>>

    @Query(
        """
        SELECT songs.* FROM songs
        INNER JOIN playlist_song_cross_ref ON songs.id = playlist_song_cross_ref.songId
        WHERE playlist_song_cross_ref.playlistId = :playlistId
        ORDER BY playlist_song_cross_ref.position ASC,
                 playlist_song_cross_ref.addedAt ASC,
                 songs.sourceVideoId ASC
        """,
    )
    suspend fun getSongsForPlaylistOnce(playlistId: Long): List<SongEntity>

    @Query(
        """
        SELECT playlists.* FROM playlists
        INNER JOIN playlist_song_cross_ref ON playlists.id = playlist_song_cross_ref.playlistId
        WHERE playlist_song_cross_ref.songId = :songId
        """,
    )
    fun getPlaylistsForSong(songId: Long): Flow<List<PlaylistEntity>>

    /** One row per (playlist, song) with the song's artwork, in playlist order - for cover mosaics and counts. */
    @Query(
        """
        SELECT playlist_song_cross_ref.playlistId AS playlistId, songs.thumbnailUrl AS thumbnailUrl
        FROM playlist_song_cross_ref
        INNER JOIN songs ON songs.id = playlist_song_cross_ref.songId
        ORDER BY playlist_song_cross_ref.playlistId, playlist_song_cross_ref.position ASC,
                 playlist_song_cross_ref.addedAt ASC, songs.sourceVideoId ASC
        """,
    )
    fun playlistArtworkRows(): Flow<List<PlaylistArtworkRow>>

    @Query("SELECT playlistId FROM playlist_song_cross_ref WHERE songId = :songId")
    fun playlistIdsForSong(songId: Long): Flow<List<Long>>

    @Query("SELECT EXISTS(SELECT 1 FROM playlist_song_cross_ref WHERE playlistId = :playlistId AND songId = :songId)")
    suspend fun isInPlaylist(playlistId: Long, songId: Long): Boolean

    @Query("SELECT COALESCE(MAX(position), -1) + 1 FROM playlist_song_cross_ref WHERE playlistId = :playlistId")
    suspend fun nextPosition(playlistId: Long): Int
}

data class PlaylistArtworkRow(
    val playlistId: Long,
    val thumbnailUrl: String?,
)
