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
        ORDER BY playlist_song_cross_ref.position ASC
        """,
    )
    fun getSongsForPlaylist(playlistId: Long): Flow<List<SongEntity>>

    @Query(
        """
        SELECT playlists.* FROM playlists
        INNER JOIN playlist_song_cross_ref ON playlists.id = playlist_song_cross_ref.playlistId
        WHERE playlist_song_cross_ref.songId = :songId
        """,
    )
    fun getPlaylistsForSong(songId: Long): Flow<List<PlaylistEntity>>

    @Query("SELECT COALESCE(MAX(position), -1) + 1 FROM playlist_song_cross_ref WHERE playlistId = :playlistId")
    suspend fun nextPosition(playlistId: Long): Int
}
