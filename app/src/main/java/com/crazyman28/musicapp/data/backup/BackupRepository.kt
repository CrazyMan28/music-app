package com.crazyman28.musicapp.data.backup

import android.content.Context
import android.net.Uri
import com.crazyman28.musicapp.data.model.CandidateSource
import com.crazyman28.musicapp.data.model.SongCandidate
import com.crazyman28.musicapp.data.repository.DownloadRepository
import com.crazyman28.musicapp.data.repository.PlaylistRepository
import dagger.hilt.android.qualifiers.ApplicationContext
import javax.inject.Inject
import javax.inject.Singleton
import kotlinx.coroutines.Dispatchers
import kotlinx.coroutines.flow.first
import kotlinx.coroutines.withContext

sealed interface BackupResult {
    data class Exported(val songs: Int, val playlists: Int) : BackupResult
    data class Imported(val playlists: Int, val alreadyHere: Int, val downloading: Int) : BackupResult
    data class Failed(val message: String) : BackupResult
}

@Singleton
class BackupRepository @Inject constructor(
    @ApplicationContext private val context: Context,
    private val playlistRepository: PlaylistRepository,
    private val downloadRepository: DownloadRepository,
) {

    /** Writes the whole library (songs + playlists) as a JSON backup to [uri]. */
    suspend fun export(uri: Uri): BackupResult = withContext(Dispatchers.IO) {
        try {
            val songs = playlistRepository.allSongs().first()
            val byId = songs.associateBy { it.id }
            val playlists = playlistRepository.allPlaylists().first().map { p ->
                BackupPlaylist(
                    name = p.name,
                    liked = playlistRepository.isLikedPlaylist(p.id),
                    createdAt = p.createdAt,
                    videoIds = playlistRepository.songsInPlaylist(p.id).first().mapNotNull { byId[it.id]?.sourceVideoId },
                )
            }
            val backup = LibraryBackup(
                exportedAt = System.currentTimeMillis(),
                songs = songs.map {
                    BackupSong(
                        videoId = it.sourceVideoId,
                        title = it.title,
                        artist = it.artist,
                        thumbnailUrl = it.thumbnailUrl,
                        durationMs = it.durationMs,
                        addedAt = it.addedAt,
                    )
                },
                playlists = playlists,
            )
            val out = context.contentResolver.openOutputStream(uri, "wt")
                ?: return@withContext BackupResult.Failed("Couldn't open that file for writing.")
            out.use { it.write(LibraryBackupCodec.encode(backup).toByteArray()) }
            BackupResult.Exported(songs = songs.size, playlists = playlists.size)
        } catch (t: Throwable) {
            BackupResult.Failed("Export failed: ${t.message ?: t.javaClass.simpleName}")
        }
    }

    /**
     * Restores playlists from a backup at [uri]. Songs already on the device are added straight to
     * their playlists; missing ones are queued for download into them (a song in several playlists
     * is queued once per playlist - the worker reuses the downloaded file for the later ones).
     */
    suspend fun import(uri: Uri): BackupResult = withContext(Dispatchers.IO) {
        val text = try {
            context.contentResolver.openInputStream(uri)?.use { it.readBytes().decodeToString() }
        } catch (t: Throwable) {
            null
        } ?: return@withContext BackupResult.Failed("Couldn't open that file.")

        val backup = LibraryBackupCodec.decode(text)
            ?: return@withContext BackupResult.Failed("That isn't a Music App library backup.")

        try {
            val local = playlistRepository.allSongs().first().associateBy { it.sourceVideoId }
            val plan = LibraryBackupCodec.plan(backup, local.keys)
            val songsById = backup.songs.associateBy { it.videoId }
            val queued = mutableSetOf<String>()

            plan.playlists.forEach { p ->
                val playlistId = if (p.liked) playlistRepository.likedPlaylistIdOrCreate() else playlistRepository.findOrCreatePlaylist(p.name)
                p.videoIds.forEach { videoId ->
                    val existing = local[videoId]
                    if (existing != null) {
                        playlistRepository.addSongToPlaylist(playlistId, existing.id)
                    } else {
                        songsById[videoId]?.let { download(it, playlistId) }
                        queued += videoId
                    }
                }
            }
            // Songs that were only in the library (no playlist).
            plan.toDownload.filter { it.videoId !in queued }.forEach {
                download(it, playlistId = null)
                queued += it.videoId
            }
            BackupResult.Imported(playlists = plan.playlists.size, alreadyHere = plan.alreadyHere.size, downloading = queued.size)
        } catch (t: Throwable) {
            BackupResult.Failed("Import failed: ${t.message ?: t.javaClass.simpleName}")
        }
    }

    private fun download(song: BackupSong, playlistId: Long?) {
        downloadRepository.startDownload(
            candidate = SongCandidate(
                videoId = song.videoId,
                title = song.title,
                channelName = song.artist,
                durationSec = song.durationMs.takeIf { it > 0 }?.div(1000),
                thumbnailUrl = song.thumbnailUrl,
                source = CandidateSource.NEWPIPE,
            ),
            artist = song.artist,
            targetPlaylistId = playlistId,
            appendIfPending = true,
        )
    }
}
