package com.crazyman28.musicapp.data.repository

import androidx.work.Data
import androidx.work.ExistingWorkPolicy
import androidx.work.OneTimeWorkRequestBuilder
import androidx.work.WorkInfo
import androidx.work.WorkManager
import androidx.work.workDataOf
import com.crazyman28.musicapp.data.download.DownloadTags
import com.crazyman28.musicapp.data.download.DownloadWorker
import com.crazyman28.musicapp.data.model.CandidateSource
import com.crazyman28.musicapp.data.model.DownloadItem
import com.crazyman28.musicapp.data.model.DownloadState
import com.crazyman28.musicapp.data.model.SongCandidate
import com.crazyman28.musicapp.data.model.bestPerVideoId
import com.crazyman28.musicapp.data.settings.KeyValueStore
import kotlinx.coroutines.flow.Flow
import kotlinx.coroutines.flow.MutableStateFlow
import kotlinx.coroutines.flow.StateFlow
import kotlinx.coroutines.flow.asStateFlow
import kotlinx.coroutines.flow.map
import kotlinx.coroutines.flow.update

class AndroidDownloadRepository(
    private val workManager: WorkManager,
    private val dismissedStore: KeyValueStore,
) : DownloadRepository {

    private val _dismissedIds = MutableStateFlow(
        dismissedStore.getString(KEY_DISMISSED_IDS, null)?.split(SEPARATOR)?.filter { it.isNotBlank() }?.toSet().orEmpty(),
    )
    override val dismissedIds: StateFlow<Set<String>> = _dismissedIds.asStateFlow()

    override fun startDownload(
        candidate: SongCandidate,
        artist: String,
        targetPlaylistId: Long?,
        appendIfPending: Boolean,
    ): String {
        val uniqueWorkName = "download_${candidate.videoId}"
        val inputData: Data = workDataOf(
            DownloadWorker.KEY_VIDEO_ID to candidate.videoId,
            DownloadWorker.KEY_TITLE to candidate.title,
            DownloadWorker.KEY_ARTIST to artist,
            DownloadWorker.KEY_TARGET_PLAYLIST_ID to (targetPlaylistId ?: -1L),
            DownloadWorker.KEY_THUMBNAIL_URL to candidate.thumbnailUrl,
        )
        val request = OneTimeWorkRequestBuilder<DownloadWorker>()
            .setInputData(inputData)
            .addTag(DownloadWorker.DOWNLOAD_TAG)
            .addTag(DownloadTags.titleTag(candidate.title))
            .addTag(DownloadTags.enqueuedAtTag(System.currentTimeMillis()))
            .addTag(DownloadTags.videoTag(candidate.videoId))
            .addTag(DownloadTags.artistTag(artist))
            .apply { candidate.thumbnailUrl?.let { addTag(DownloadTags.thumbnailTag(it)) } }
            .apply { targetPlaylistId?.let { addTag(DownloadTags.playlistTag(it)) } }
            .build()

        // KEEP silently drops a new request whenever unfinished unique work still exists.
        // That makes Search/Ask "Download" / Failed→Retry look dead after a stuck ENQUEUED
        // job or when an older FAILED WorkInfo is still tagged. REPLACE matches what users
        // expect from an explicit tap; batch importers pass appendIfPending=true instead.
        val policy = if (appendIfPending) ExistingWorkPolicy.APPEND_OR_REPLACE else ExistingWorkPolicy.REPLACE
        workManager.enqueueUniqueWork(uniqueWorkName, policy, request)
        return uniqueWorkName
    }

    fun observeAllDownloads(): Flow<List<WorkInfo>> =
        workManager.getWorkInfosByTagFlow(DownloadWorker.DOWNLOAD_TAG)

    override fun observeDownloads(): Flow<List<DownloadItem>> =
        observeAllDownloads().map { infos ->
            infos.sortedByDescending { DownloadTags.enqueuedAtFrom(it.tags) ?: Long.MIN_VALUE }
                .mapNotNull { it.toDownloadItem() }
                .bestPerVideoId()
        }

    override fun cancel(videoId: String) {
        workManager.cancelUniqueWork("download_$videoId")
    }

    override fun retry(item: DownloadItem) {
        dismiss(item.workId)
        // Cancel first so REPLACE isn't racing a still-running attempt the UI no longer shows.
        cancel(item.videoId)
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

    private fun WorkInfo.toDownloadItem(): DownloadItem? {
        val videoId = DownloadTags.videoIdFrom(tags) ?: return null
        val percent = progress.getInt(DownloadWorker.KEY_PROGRESS_PERCENT, -1)
        val downloadState = when (state) {
            WorkInfo.State.ENQUEUED, WorkInfo.State.BLOCKED -> DownloadState.QUEUED
            WorkInfo.State.RUNNING ->
                if (progress.getString(DownloadWorker.KEY_STAGE) == DownloadWorker.STAGE_DOWNLOADING) DownloadState.DOWNLOADING
                else DownloadState.PREPARING
            WorkInfo.State.SUCCEEDED -> DownloadState.DONE
            WorkInfo.State.FAILED -> DownloadState.FAILED
            WorkInfo.State.CANCELLED -> DownloadState.CANCELLED
        }
        return DownloadItem(
            workId = id.toString(),
            videoId = videoId,
            title = progress.getString(DownloadWorker.KEY_TITLE)?.takeIf { it.isNotBlank() }
                ?: outputData.getString(DownloadWorker.KEY_TITLE)?.takeIf { it.isNotBlank() }
                ?: DownloadTags.titleFrom(tags)
                ?: videoId,
            artist = DownloadTags.artistFrom(tags).orEmpty(),
            thumbnailUrl = DownloadTags.thumbnailFrom(tags),
            targetPlaylistId = DownloadTags.playlistIdFrom(tags),
            state = downloadState,
            progress = when (downloadState) {
                DownloadState.DOWNLOADING -> percent.takeIf { it >= 0 }?.let { it / 100f }
                DownloadState.DONE -> 1f
                else -> null
            },
            errorMessage = if (downloadState == DownloadState.FAILED) {
                outputData.getString(DownloadWorker.KEY_RESULT_ERROR)?.takeIf { it.isNotBlank() }
                    ?: "The download never started - the background worker failed before it could run."
            } else {
                null
            },
            songId = outputData.getLong(DownloadWorker.KEY_RESULT_SONG_ID, -1L).takeIf { it >= 0L },
        )
    }

    override fun dismiss(workId: String) {
        _dismissedIds.update { it + workId }
        dismissedStore.putString(KEY_DISMISSED_IDS, _dismissedIds.value.joinToString(SEPARATOR))
    }

    override fun clearFinished() {
        workManager.pruneWork()
        _dismissedIds.value = emptySet()
        dismissedStore.putString(KEY_DISMISSED_IDS, null)
    }

    private companion object {
        const val KEY_DISMISSED_IDS = "dismissed_work_ids"
        const val SEPARATOR = ","
    }
}
