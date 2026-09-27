package com.crazyman28.musicapp.data.repository

import com.crazyman28.musicapp.data.db.SongDao
import com.crazyman28.musicapp.data.db.SongEntity
import com.crazyman28.musicapp.data.model.CandidateSource
import com.crazyman28.musicapp.data.model.DownloadItem
import com.crazyman28.musicapp.data.model.DownloadState
import com.crazyman28.musicapp.data.model.SongCandidate
import com.crazyman28.musicapp.data.network.AppHttpClient
import com.crazyman28.musicapp.data.newpipe.NewPipeStreamResolver
import com.crazyman28.musicapp.data.newpipe.StreamResolveResult
import com.crazyman28.musicapp.data.settings.KeyValueStore
import com.crazyman28.musicapp.util.currentTimeMillis
import java.io.File
import kotlinx.coroutines.CoroutineScope
import kotlinx.coroutines.Dispatchers
import kotlinx.coroutines.Job
import kotlinx.coroutines.SupervisorJob
import kotlinx.coroutines.flow.Flow
import kotlinx.coroutines.flow.MutableStateFlow
import kotlinx.coroutines.flow.StateFlow
import kotlinx.coroutines.flow.asStateFlow
import kotlinx.coroutines.flow.map
import kotlinx.coroutines.flow.update
import kotlinx.coroutines.launch
import kotlinx.coroutines.sync.Semaphore
import kotlinx.coroutines.sync.withPermit
import kotlinx.coroutines.withContext
import okhttp3.Request

/** Desktop's DownloadRepository actual: an in-process coroutine job queue instead of WorkManager
 * (no OS-level persisted scheduler on desktop - "restart-safe" means "resume on next launch", not
 * "runs while the app is closed", since this app isn't scoped to keep running in a tray). */
class DesktopDownloadRepository(
    private val songDao: SongDao,
    private val playlistRepository: PlaylistRepository,
    private val dismissedStore: KeyValueStore,
) : DownloadRepository {
    private val scope = CoroutineScope(SupervisorJob() + Dispatchers.Default)
    private val semaphore = Semaphore(MAX_CONCURRENT)
    private val streamResolver = NewPipeStreamResolver()

    private data class Entry(val item: DownloadItem, val candidate: SongCandidate, val artist: String, val job: Job?)

    private val entries = MutableStateFlow<Map<String, Entry>>(emptyMap())
    private val _dismissedIds = MutableStateFlow(
        dismissedStore.getString(KEY_DISMISSED_IDS, null)?.split(",")?.filter { it.isNotBlank() }?.toSet().orEmpty(),
    )
    override val dismissedIds: StateFlow<Set<String>> = _dismissedIds.asStateFlow()

    override fun observeDownloads(): Flow<List<DownloadItem>> =
        entries.map { map -> map.values.map { it.item }.sortedByDescending { it.workId } }

    override fun startDownload(
        candidate: SongCandidate,
        artist: String,
        targetPlaylistId: Long?,
        appendIfPending: Boolean,
    ): String {
        val existingId = "download_${candidate.videoId}"
        val alreadyActive = entries.value[existingId]?.item?.isActive == true
        if (alreadyActive && !appendIfPending) return existingId

        val item = DownloadItem(
            workId = existingId,
            videoId = candidate.videoId,
            title = candidate.title,
            artist = artist,
            thumbnailUrl = candidate.thumbnailUrl,
            targetPlaylistId = targetPlaylistId,
            state = DownloadState.QUEUED,
            progress = null,
        )
        val job = scope.launch { runDownload(existingId, candidate, artist, targetPlaylistId) }
        entries.update { it + (existingId to Entry(item, candidate, artist, job)) }
        return existingId
    }

    private suspend fun runDownload(id: String, candidate: SongCandidate, artist: String, targetPlaylistId: Long?) {
        semaphore.withPermit {
            update(id) { it.copy(state = DownloadState.PREPARING) }
            try {
                val existing = songDao.findBySourceVideoId(candidate.videoId)
                if (existing != null) {
                    targetPlaylistId?.let { playlistRepository.addSongToPlaylist(it, existing.id) }
                    update(id) { it.copy(state = DownloadState.DONE, progress = 1f, songId = existing.id) }
                    return
                }

                val resolved = streamResolver.resolveAudioStream(candidate.videoId, fallbackTitle = candidate.title, fallbackArtist = artist)
                if (resolved is StreamResolveResult.Failed) {
                    update(id) { it.copy(state = DownloadState.FAILED, errorMessage = resolved.message) }
                    return
                }
                val stream = (resolved as StreamResolveResult.Resolved).stream

                update(id) { it.copy(state = DownloadState.DOWNLOADING, progress = 0f) }
                val outputDir = File(File(System.getProperty("user.home"), "AppData/Local/MusicApp"), "music").apply { mkdirs() }
                val outputFile = File(outputDir, "${candidate.videoId}.${stream.fileExtension}")
                downloadToFile(stream.url, outputFile) { fraction -> update(id) { it.copy(progress = fraction) } }

                val songId = songDao.insert(
                    SongEntity(
                        title = candidate.title,
                        artist = artist,
                        sourceVideoId = candidate.videoId,
                        localUri = outputFile.toURI().toString(),
                        durationMs = 0L,
                        addedAt = currentTimeMillis(),
                        thumbnailUrl = candidate.thumbnailUrl,
                        sourceFormat = stream.fileExtension,
                    ),
                )
                targetPlaylistId?.let { playlistRepository.addSongToPlaylist(it, songId) }
                update(id) { it.copy(state = DownloadState.DONE, progress = 1f, songId = songId) }
            } catch (t: Throwable) {
                update(id) { it.copy(state = DownloadState.FAILED, errorMessage = "Download failed: ${t.message ?: t::class.simpleName}") }
            }
        }
    }

    private suspend fun downloadToFile(url: String, outputFile: File, onProgress: (Float) -> Unit) = withContext(Dispatchers.IO) {
        val request = Request.Builder().url(url).build()
        AppHttpClient.instance.newCall(request).execute().use { response ->
            if (!response.isSuccessful) error("HTTP ${response.code} downloading audio stream")
            val body = response.body ?: error("Empty response body")
            val total = body.contentLength()
            var written = 0L
            body.byteStream().use { input ->
                outputFile.outputStream().use { output ->
                    val buffer = ByteArray(8 * 1024)
                    while (true) {
                        val read = input.read(buffer)
                        if (read == -1) break
                        output.write(buffer, 0, read)
                        written += read
                        if (total > 0) onProgress((written.toFloat() / total).coerceIn(0f, 1f))
                    }
                }
            }
        }
    }

    private fun update(id: String, transform: (DownloadItem) -> DownloadItem) {
        entries.update { map -> map[id]?.let { e -> map + (id to e.copy(item = transform(e.item))) } ?: map }
    }

    override fun cancel(videoId: String) {
        val id = "download_$videoId"
        entries.value[id]?.job?.cancel()
        update(id) { it.copy(state = DownloadState.CANCELLED) }
    }

    override fun retry(item: DownloadItem) {
        dismiss(item.workId)
        startDownload(
            candidate = SongCandidate(
                videoId = item.videoId,
                title = item.title,
                channelName = item.artist,
                durationSec = null,
                thumbnailUrl = item.thumbnailUrl,
                source = CandidateSource.NEWPIPE,
            ),
            artist = item.artist,
            targetPlaylistId = item.targetPlaylistId,
        )
    }

    override fun dismiss(workId: String) {
        _dismissedIds.update { it + workId }
        dismissedStore.putString(KEY_DISMISSED_IDS, _dismissedIds.value.joinToString(","))
        entries.update { it - workId }
    }

    override fun clearFinished() {
        entries.update { map -> map.filterValues { it.item.isActive } }
        _dismissedIds.value = emptySet()
        dismissedStore.putString(KEY_DISMISSED_IDS, null)
    }

    private companion object {
        const val KEY_DISMISSED_IDS = "dismissed_work_ids"
        const val MAX_CONCURRENT = 3
    }
}
