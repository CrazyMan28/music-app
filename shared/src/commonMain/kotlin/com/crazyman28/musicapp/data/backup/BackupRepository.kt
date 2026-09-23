package com.crazyman28.musicapp.data.backup

import com.crazyman28.musicapp.data.model.CandidateSource
import com.crazyman28.musicapp.data.model.SongCandidate
import com.crazyman28.musicapp.data.repository.DownloadRepository
import com.crazyman28.musicapp.data.repository.PlaylistRepository
import com.crazyman28.musicapp.util.currentTimeMillis
import com.crazyman28.musicapp.util.PlatformFileRef
import com.crazyman28.musicapp.util.readBytes
import com.crazyman28.musicapp.util.writeBytes
import kotlinx.coroutines.Dispatchers
import kotlinx.coroutines.flow.first
import kotlinx.coroutines.withContext

sealed interface BackupResult {
    data class Exported(val songs: Int, val playlists: Int) : BackupResult
    data class Imported(val playlists: Int, val alreadyHere: Int, val downloading: Int) : BackupResult
    data class Failed(val message: String) : BackupResult
}

class BackupRepository(
    private val playlistRepository: PlaylistRepository,
    private val downloadRepository: DownloadRepository,
) {

    /** Writes the whole library (songs + playlists) as a JSON backup to [fileRef]. */
    suspend fun export(fileRef: PlatformFileRef): BackupResult = withContext(Dispatchers.Default) {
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
                exportedAt = currentTimeMillis(),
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
            val ok = fileRef.writeBytes(LibraryBackupCodec.encode(backup).encodeToByteArray())
            if (!ok) return@withContext BackupResult.Failed("Couldn't open that file for writing.")
            BackupResult.Exported(songs = songs.size, playlists = playlists.size)
        } catch (t: Throwable) {
            BackupResult.Failed("Export failed: ${t.message ?: "unknown error"}")
        }
    }

    /**
     * Restores playlists from a backup at [fileRef]. Songs already on the device are added
     * straight to their playlists; missing ones are queued for download into them.
     */
    suspend fun import(fileRef: PlatformFileRef): BackupResult = withContext(Dispatchers.Default) {
        val bytes = try {
            fileRef.readBytes()
        } catch (t: Throwable) {
            null
        } ?: return@withContext BackupResult.Failed("Couldn't open that file.")
        val text = bytes.decodeToString()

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
            plan.toDownload.filter { it.videoId !in queued }.forEach {
                download(it, playlistId = null)
                queued += it.videoId
            }
            BackupResult.Imported(playlists = plan.playlists.size, alreadyHere = plan.alreadyHere.size, downloading = queued.size)
        } catch (t: Throwable) {
            BackupResult.Failed("Import failed: ${t.message ?: "unknown error"}")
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
