package com.crazyman28.musicapp.data.repository

import com.crazyman28.musicapp.data.db.PlaylistDao
import com.crazyman28.musicapp.data.db.PlaylistEntity
import com.crazyman28.musicapp.data.db.PlaylistSongCrossRef
import com.crazyman28.musicapp.data.db.PlaylistSongCrossRefDao
import com.crazyman28.musicapp.data.db.SongDao
import com.crazyman28.musicapp.data.db.SongEntity
import javax.inject.Inject
import javax.inject.Singleton
import kotlinx.coroutines.flow.Flow

@Singleton
class PlaylistRepository @Inject constructor(
    private val playlistDao: PlaylistDao,
    private val songDao: SongDao,
    private val crossRefDao: PlaylistSongCrossRefDao,
) {
    fun allPlaylists(): Flow<List<PlaylistEntity>> = playlistDao.getAllPlaylists()

    fun playlist(id: Long): Flow<PlaylistEntity?> = playlistDao.getPlaylistById(id)

    fun songsInPlaylist(playlistId: Long): Flow<List<SongEntity>> =
        crossRefDao.getSongsForPlaylist(playlistId)

    fun allSongs(): Flow<List<SongEntity>> = songDao.getAll()

    suspend fun createPlaylist(name: String): Long =
        playlistDao.insert(PlaylistEntity(name = name, createdAt = System.currentTimeMillis()))

    /** Re-importing the same Spotify playlist fills the existing one instead of making a copy. */
    suspend fun findOrCreatePlaylist(name: String): Long =
        playlistDao.findByName(name)?.id ?: createPlaylist(name)

    suspend fun renamePlaylist(id: Long, newName: String) = playlistDao.rename(id, newName)

    suspend fun deletePlaylist(id: Long) = playlistDao.delete(id)

    suspend fun addSongToPlaylist(playlistId: Long, songId: Long) {
        val position = crossRefDao.nextPosition(playlistId)
        crossRefDao.addSongToPlaylist(
            PlaylistSongCrossRef(
                playlistId = playlistId,
                songId = songId,
                position = position,
                addedAt = System.currentTimeMillis(),
            ),
        )
    }

    suspend fun removeSongFromPlaylist(playlistId: Long, songId: Long) =
        crossRefDao.removeSongFromPlaylist(playlistId, songId)

    suspend fun deleteSong(song: SongEntity) = songDao.delete(song)
}
