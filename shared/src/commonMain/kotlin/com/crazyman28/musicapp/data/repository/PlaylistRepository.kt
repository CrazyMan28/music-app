package com.crazyman28.musicapp.data.repository

import com.crazyman28.musicapp.data.db.PlaylistDao
import com.crazyman28.musicapp.data.db.PlaylistEntity
import com.crazyman28.musicapp.data.db.PlaylistSongCrossRef
import com.crazyman28.musicapp.data.db.PlaylistSongCrossRefDao
import com.crazyman28.musicapp.data.db.SongDao
import com.crazyman28.musicapp.data.db.SongEntity
import com.crazyman28.musicapp.data.model.PlaylistSummary
import com.crazyman28.musicapp.data.settings.AppPreferences
import com.crazyman28.musicapp.util.deleteLocalFile
import com.crazyman28.musicapp.util.currentTimeMillis
import kotlinx.coroutines.Dispatchers
import kotlinx.coroutines.ExperimentalCoroutinesApi
import kotlinx.coroutines.flow.Flow
import kotlinx.coroutines.flow.MutableStateFlow
import kotlinx.coroutines.flow.combine
import kotlinx.coroutines.flow.flatMapLatest
import kotlinx.coroutines.flow.flowOf
import kotlinx.coroutines.flow.map
import kotlinx.coroutines.withContext

class PlaylistRepository(
    private val playlistDao: PlaylistDao,
    private val songDao: SongDao,
    private val crossRefDao: PlaylistSongCrossRefDao,
    private val appPreferences: AppPreferences,
) {
    private val likedPlaylistId = MutableStateFlow(appPreferences.likedPlaylistId)

    fun allPlaylists(): Flow<List<PlaylistEntity>> = playlistDao.getAllPlaylists()

    fun playlist(id: Long): Flow<PlaylistEntity?> = playlistDao.getPlaylistById(id)

    fun songsInPlaylist(playlistId: Long): Flow<List<SongEntity>> =
        crossRefDao.getSongsForPlaylist(playlistId)

    fun allSongs(): Flow<List<SongEntity>> = songDao.getAll()

    suspend fun allSongsOnce(): List<SongEntity> = songDao.getAllOnce()

    /** Playlists with song counts and up to four cover images each; "Liked Songs" first. */
    fun playlistSummaries(): Flow<List<PlaylistSummary>> =
        combine(playlistDao.getAllPlaylists(), crossRefDao.playlistArtworkRows(), likedPlaylistId) { playlists, rows, likedId ->
            val byPlaylist = rows.groupBy { it.playlistId }
            playlists.map { p ->
                val songs = byPlaylist[p.id].orEmpty()
                PlaylistSummary(
                    id = p.id,
                    name = p.name,
                    createdAt = p.createdAt,
                    songCount = songs.size,
                    artworkUrls = songs.mapNotNull { it.thumbnailUrl }.distinct().take(4),
                    isLiked = p.id == likedId,
                )
            }.sortedByDescending { it.isLiked }
        }

    /** Ids of playlists that contain [songId] (for checkmarks in the playlist picker). */
    fun playlistIdsForSong(songId: Long): Flow<Set<Long>> =
        crossRefDao.playlistIdsForSong(songId).map { it.toSet() }

    @OptIn(ExperimentalCoroutinesApi::class)
    fun likedSongIds(): Flow<Set<Long>> = likedPlaylistId.flatMapLatest { id ->
        if (id == null) flowOf(emptySet()) else crossRefDao.getSongsForPlaylist(id).map { songs -> songs.map { it.id }.toSet() }
    }

    fun isLikedPlaylist(playlistId: Long): Boolean = likedPlaylistId.value == playlistId

    suspend fun createPlaylist(name: String): Long =
        playlistDao.insert(PlaylistEntity(name = name, createdAt = currentTimeMillis()))

    /** Re-importing the same Spotify playlist fills the existing one instead of making a copy. */
    suspend fun findOrCreatePlaylist(name: String): Long =
        playlistDao.findByName(name)?.id ?: createPlaylist(name)

    suspend fun renamePlaylist(id: Long, newName: String) = playlistDao.rename(id, newName)

    suspend fun deletePlaylist(id: Long) {
        playlistDao.delete(id)
        if (likedPlaylistId.value == id) {
            appPreferences.likedPlaylistId = null
            likedPlaylistId.value = null
        }
    }

    suspend fun addSongToPlaylist(playlistId: Long, songId: Long) {
        val position = crossRefDao.nextPosition(playlistId)
        crossRefDao.addSongToPlaylist(
            PlaylistSongCrossRef(
                playlistId = playlistId,
                songId = songId,
                position = position,
                addedAt = currentTimeMillis(),
            ),
        )
    }

    suspend fun removeSongFromPlaylist(playlistId: Long, songId: Long) =
        crossRefDao.removeSongFromPlaylist(playlistId, songId)

    /** Moves a song between playlists (added to the end of [toPlaylistId]). */
    suspend fun moveSong(fromPlaylistId: Long, toPlaylistId: Long, songId: Long) {
        if (fromPlaylistId == toPlaylistId) return
        addSongToPlaylist(toPlaylistId, songId)
        removeSongFromPlaylist(fromPlaylistId, songId)
    }

    suspend fun deleteSong(song: SongEntity) = songDao.delete(song)

    /** Deletes the song row (cascading out of every playlist) and its audio file on disk. */
    suspend fun deleteSongAndFile(song: SongEntity) {
        songDao.delete(song)
        withContext(Dispatchers.IO) {
            runCatching { deleteLocalFile(song.localUri) }
        }
    }

    suspend fun updateSongDuration(songId: Long, durationMs: Long) = songDao.updateDurationIfUnknown(songId, durationMs)

    /** Adds/removes [songId] from the "Liked Songs" playlist, creating it on first use. */
    suspend fun toggleLiked(songId: Long): Boolean {
        val id = ensureLikedPlaylist()
        val liked = crossRefDao.isInPlaylist(id, songId)
        if (liked) removeSongFromPlaylist(id, songId) else addSongToPlaylist(id, songId)
        return !liked
    }

    /** The "Liked Songs" playlist id, creating the playlist if needed (used by backup import). */
    suspend fun likedPlaylistIdOrCreate(): Long = ensureLikedPlaylist()

    private suspend fun ensureLikedPlaylist(): Long {
        likedPlaylistId.value?.let { id -> if (playlistDao.findById(id) != null) return id }
        val id = createPlaylist(LIKED_SONGS_NAME)
        appPreferences.likedPlaylistId = id
        likedPlaylistId.value = id
        return id
    }

    companion object {
        const val LIKED_SONGS_NAME = "Liked Songs"
    }
}
