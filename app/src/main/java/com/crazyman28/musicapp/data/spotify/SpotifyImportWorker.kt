package com.crazyman28.musicapp.data.spotify

import android.content.Context
import android.content.pm.ServiceInfo
import android.os.Build
import android.util.Log
import androidx.hilt.work.HiltWorker
import androidx.work.CoroutineWorker
import androidx.work.ForegroundInfo
import androidx.work.WorkerParameters
import androidx.work.workDataOf
import com.crazyman28.musicapp.data.db.SongDao
import com.crazyman28.musicapp.data.download.DownloadNotifications
import com.crazyman28.musicapp.data.download.describe
import com.crazyman28.musicapp.data.model.SongAlternate
import com.crazyman28.musicapp.data.model.SongQuery
import com.crazyman28.musicapp.data.repository.DownloadRepository
import com.crazyman28.musicapp.data.repository.PlaylistRepository
import com.crazyman28.musicapp.data.repository.SongSearchRepository
import com.crazyman28.musicapp.util.NetworkResult
import dagger.assisted.Assisted
import dagger.assisted.AssistedInject
import java.io.File
import kotlin.coroutines.cancellation.CancellationException
import kotlinx.coroutines.Dispatchers
import kotlinx.coroutines.delay
import kotlinx.coroutines.withContext
import kotlinx.serialization.builtins.ListSerializer
import kotlinx.serialization.json.Json

/**
 * Rebuilds uploaded Spotify playlists locally: for every track, search YouTube on-device, take
 * the best-ranked match, and queue a normal download into a playlist with the same name. The
 * downloads themselves run as ordinary [com.crazyman28.musicapp.data.download.DownloadWorker]s
 * and show up in the Library's Downloads list.
 */
@HiltWorker
class SpotifyImportWorker @AssistedInject constructor(
    @Assisted appContext: Context,
    @Assisted workerParams: WorkerParameters,
    private val songSearchRepository: SongSearchRepository,
    private val downloadRepository: DownloadRepository,
    private val playlistRepository: PlaylistRepository,
    private val songDao: SongDao,
    private val notifications: DownloadNotifications,
) : CoroutineWorker(appContext, workerParams) {

    override suspend fun getForegroundInfo(): ForegroundInfo = buildForegroundInfo(0, 0)

    override suspend fun doWork(): Result = withContext(Dispatchers.IO) {
        val file = inputData.getString(KEY_FILE_PATH)?.let(::File)
        if (file == null || !file.exists()) {
            return@withContext Result.failure(workDataOf(KEY_ERROR to "The uploaded file is gone - please upload it again."))
        }
        try {
            val playlists = Json.decodeFromString(ListSerializer(ImportedPlaylist.serializer()), file.readText())
            val total = playlists.sumOf { it.tracks.size }
            var done = 0
            var queued = 0
            val notFound = mutableListOf<String>()

            for (playlist in playlists) {
                val playlistId = playlistRepository.findOrCreatePlaylist(playlist.name)
                for (track in playlist.tracks) {
                    reportProgress(done, total)
                    if (importTrack(track, playlistId)) queued++ else notFound += track.label()
                    done++
                    // Space out searches so YouTube doesn't start refusing them.
                    delay(SEARCH_SPACING_MS)
                }
            }

            file.delete()
            Log.i(TAG, "Spotify import finished: $queued of $total songs queued, ${notFound.size} not found")
            Result.success(
                workDataOf(
                    KEY_TOTAL to total,
                    KEY_QUEUED to queued,
                    KEY_PLAYLIST_COUNT to playlists.size,
                    KEY_NOT_FOUND to notFound.take(MAX_NOT_FOUND_LISTED).joinToString("\n"),
                    KEY_NOT_FOUND_COUNT to notFound.size,
                ),
            )
        } catch (t: Throwable) {
            if (t is CancellationException) throw t
            Log.e(TAG, "Spotify import failed", t)
            file.delete()
            Result.failure(workDataOf(KEY_ERROR to "Import failed: ${t.describe()}"))
        }
    }

    /** True if the song was queued for download (or was already downloaded and just added). */
    private suspend fun importTrack(track: ImportedTrack, playlistId: Long): Boolean {
        val query = SongQuery(
            title = track.title,
            artist = track.artist,
            // If "title artist" finds nothing, try the title on its own.
            alternates = if (track.artist.isNotBlank()) listOf(SongAlternate(track.title, "")) else emptyList(),
            searchQuery = listOf(track.title, track.artist).filter { it.isNotBlank() }.joinToString(" "),
        )
        val result = songSearchRepository.search(query, onDeviceOnly = true)
        val best = (result as? NetworkResult.Success)?.data?.firstOrNull()
        if (best == null) {
            Log.w(TAG, "No match for ${track.label()}: ${(result as? NetworkResult.Error)?.message ?: "no results"}")
            return false
        }

        val existing = songDao.findBySourceVideoId(best.videoId)
        if (existing != null) {
            playlistRepository.addSongToPlaylist(playlistId, existing.id)
        } else {
            // Store the clean Spotify title rather than the YouTube video title.
            downloadRepository.startDownload(
                candidate = best.copy(title = track.title),
                artist = track.artist,
                targetPlaylistId = playlistId,
                appendIfPending = true,
            )
        }
        return true
    }

    private suspend fun reportProgress(done: Int, total: Int) {
        setProgress(workDataOf(KEY_DONE to done, KEY_TOTAL to total))
        try {
            setForeground(buildForegroundInfo(done, total))
        } catch (t: Throwable) {
            if (t is CancellationException) throw t
            Log.w(TAG, "Couldn't run import as foreground work; continuing in background", t)
        }
    }

    private fun buildForegroundInfo(done: Int, total: Int): ForegroundInfo {
        val notification = notifications.buildImportNotification(done, total)
        return if (Build.VERSION.SDK_INT >= Build.VERSION_CODES.Q) {
            ForegroundInfo(DownloadNotifications.IMPORT_NOTIFICATION_ID, notification, ServiceInfo.FOREGROUND_SERVICE_TYPE_DATA_SYNC)
        } else {
            ForegroundInfo(DownloadNotifications.IMPORT_NOTIFICATION_ID, notification)
        }
    }

    private fun ImportedTrack.label(): String = if (artist.isBlank()) title else "$title - $artist"

    companion object {
        private const val TAG = "SpotifyImportWorker"
        private const val SEARCH_SPACING_MS = 400L
        private const val MAX_NOT_FOUND_LISTED = 20

        const val KEY_FILE_PATH = "file_path"
        const val KEY_DONE = "done"
        const val KEY_TOTAL = "total"
        const val KEY_QUEUED = "queued"
        const val KEY_PLAYLIST_COUNT = "playlist_count"
        const val KEY_NOT_FOUND = "not_found"
        const val KEY_NOT_FOUND_COUNT = "not_found_count"
        const val KEY_ERROR = "error"
    }
}
