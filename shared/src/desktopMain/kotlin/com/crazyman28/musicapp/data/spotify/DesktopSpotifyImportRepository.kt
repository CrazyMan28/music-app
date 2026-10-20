package com.crazyman28.musicapp.data.spotify

import com.crazyman28.musicapp.data.db.SongDao
import com.crazyman28.musicapp.data.model.SongAlternate
import com.crazyman28.musicapp.data.model.SongQuery
import com.crazyman28.musicapp.data.repository.DownloadRepository
import com.crazyman28.musicapp.data.repository.PlaylistRepository
import com.crazyman28.musicapp.data.repository.SongSearchRepository
import com.crazyman28.musicapp.ui.library.ImportStatus
import com.crazyman28.musicapp.ui.library.importDoneMessage
import com.crazyman28.musicapp.util.DesktopFileRef
import com.crazyman28.musicapp.util.NetworkResult
import com.crazyman28.musicapp.util.PlatformFileRef
import com.crazyman28.musicapp.util.describe
import kotlin.coroutines.cancellation.CancellationException
import kotlinx.coroutines.CoroutineScope
import kotlinx.coroutines.Dispatchers
import kotlinx.coroutines.SupervisorJob
import kotlinx.coroutines.delay
import kotlinx.coroutines.flow.Flow
import kotlinx.coroutines.flow.MutableStateFlow
import kotlinx.coroutines.flow.combine
import kotlinx.coroutines.launch
import kotlinx.coroutines.withContext

/** Desktop's SpotifyImportRepository actual: same algorithm as the Android WorkManager version
 * (SpotifyImportWorker), run as a plain coroutine instead - no OS-level scheduler needed since
 * this isn't a multi-hour job. */
class DesktopSpotifyImportRepository(
    private val songSearchRepository: SongSearchRepository,
    private val downloadRepository: DownloadRepository,
    private val playlistRepository: PlaylistRepository,
    private val songDao: SongDao,
) : SpotifyImportRepository {
    private val scope = CoroutineScope(SupervisorJob() + Dispatchers.Default)
    private val current = MutableStateFlow<ImportStatus?>(null)

    override suspend fun startImport(fileRef: PlatformFileRef): ImportStartResult = withContext(Dispatchers.IO) {
        val file = (fileRef as DesktopFileRef).file
        if (file.length() > MAX_FILE_BYTES) return@withContext ImportStartResult.Failed("That file is too big (over 50 MB).")
        val bytes = try {
            file.readBytes()
        } catch (t: Throwable) {
            null
        } ?: return@withContext ImportStartResult.Failed("Couldn't open that file.")

        val report = SpotifyImportParser.parseWithReport(fileRef.displayName, bytes)
        val playlists = report.playlists
        if (playlists.isEmpty()) {
            return@withContext ImportStartResult.Failed(
                "No songs found in that file. Upload the my_spotify_data.zip from Spotify's " +
                    "\"Download your data\" email (Account data or Extended streaming history), or a playlist CSV. " +
                    report.describe(),
            )
        }

        scope.launch { runImport(playlists) }
        ImportStartResult.Started(playlistCount = playlists.size, trackCount = playlists.sumOf { it.tracks.size })
    }

    override fun observeImportStatus(dismissedIds: Flow<Set<String>>): Flow<ImportStatus?> =
        combine(current, dismissedIds) { status, dismissed ->
            status?.takeUnless { it.id in dismissed }
        }

    private suspend fun runImport(playlists: List<ImportedPlaylist>) {
        current.value = ImportStatus(id = JOB_ID, isRunning = true, message = "Starting import...", notFound = emptyList(), isError = false)
        try {
            val total = playlists.sumOf { it.tracks.size }
            var done = 0
            var queued = 0
            val notFound = mutableListOf<String>()

            for (playlist in playlists) {
                val playlistId = playlistRepository.findOrCreatePlaylist(playlist.name)
                for (track in playlist.tracks) {
                    current.value = ImportStatus(
                        id = JOB_ID,
                        isRunning = true,
                        message = if (total > 0) "Finding songs... $done of $total" else "Starting import...",
                        notFound = emptyList(),
                        isError = false,
                    )
                    if (importTrack(track, playlistId)) queued++ else notFound += track.label()
                    done++
                    delay(SEARCH_SPACING_MS)
                }
            }

            current.value = ImportStatus(
                id = JOB_ID,
                isRunning = false,
                message = importDoneMessage(queued, playlists.size, notFound.size),
                notFound = notFound.take(MAX_NOT_FOUND_LISTED),
                isError = false,
            )
        } catch (t: Throwable) {
            if (t is CancellationException) throw t
            current.value = ImportStatus(id = JOB_ID, isRunning = false, message = "Import failed: ${t.describe()}", notFound = emptyList(), isError = true)
        }
    }

    private suspend fun importTrack(track: ImportedTrack, playlistId: Long): Boolean {
        val query = SongQuery(
            title = track.title,
            artist = track.artist,
            alternates = if (track.artist.isNotBlank()) listOf(SongAlternate(track.title, "")) else emptyList(),
            searchQuery = listOf(track.title, track.artist).filter { it.isNotBlank() }.joinToString(" "),
        )
        val result = songSearchRepository.search(query, onDeviceOnly = true)
        val best = (result as? NetworkResult.Success)?.data?.firstOrNull() ?: return false

        val existing = songDao.findBySourceVideoId(best.videoId)
        if (existing != null) {
            playlistRepository.addSongToPlaylist(playlistId, existing.id)
        } else {
            downloadRepository.startDownload(
                candidate = best.copy(title = track.title),
                artist = track.artist,
                targetPlaylistId = playlistId,
                appendIfPending = true,
            )
        }
        return true
    }

    private fun ImportedTrack.label(): String = if (artist.isBlank()) title else "$title - $artist"

    private companion object {
        const val JOB_ID = "spotify_import"
        const val SEARCH_SPACING_MS = 400L
        const val MAX_NOT_FOUND_LISTED = 20
        const val MAX_FILE_BYTES = 50L * 1024 * 1024
    }
}
