package com.crazyman28.musicapp.data.repository

import android.content.Context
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
import dagger.hilt.android.qualifiers.ApplicationContext
import javax.inject.Inject
import javax.inject.Singleton
import kotlinx.coroutines.flow.Flow
import kotlinx.coroutines.flow.MutableStateFlow
import kotlinx.coroutines.flow.StateFlow
import kotlinx.coroutines.flow.asStateFlow
import kotlinx.coroutines.flow.map
import kotlinx.coroutines.flow.update

@Singleton
class DownloadRepository @Inject constructor(
    @ApplicationContext private val context: Context,
) {
    private val workManager = WorkManager.getInstance(context)

    // WorkManager can't delete a single finished WorkInfo, so per-row dismissals are remembered
    // here (persisted, so a dismissed stale failure stays gone across restarts).
    private val prefs = context.getSharedPreferences(PREFS_NAME, Context.MODE_PRIVATE)
    private val _dismissedIds = MutableStateFlow(prefs.getStringSet(KEY_DISMISSED_IDS, emptySet()).orEmpty().toSet())
    val dismissedIds: StateFlow<Set<String>> = _dismissedIds.asStateFlow()

    /**
     * [appendIfPending] queues this request behind an unfinished download of the same video
     * instead of dropping it, so the song still lands in [targetPlaylistId] (the worker finds the
     * already-downloaded song and just adds it). Used by imports, where one song can be in
     * several playlists.
     */
    fun startDownload(
        candidate: SongCandidate,
        artist: String,
        targetPlaylistId: Long?,
        appendIfPending: Boolean = false,
    ): String {
        val uniqueWorkName = "download_${candidate.videoId}"
        val inputData: Data = workDataOf(
            DownloadWorker.KEY_VIDEO_ID to candidate.videoId,
            DownloadWorker.KEY_TITLE to candidate.title,
            DownloadWorker.KEY_ARTIST to artist,
            DownloadWorker.KEY_TARGET_PLAYLIST_ID to (targetPlaylistId ?: -1L),
            DownloadWorker.KEY_THUMBNAIL_URL to candidate.thumbnailUrl,
        )
        // Title and enqueue time also go in tags: WorkInfo exposes tags even when the worker
        // never ran (so progress/output data are empty), and entries without the timestamp tag
        // are recognizably stale ones from an older build.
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

        val policy = if (appendIfPending) ExistingWorkPolicy.APPEND_OR_REPLACE else ExistingWorkPolicy.KEEP
        workManager.enqueueUniqueWork(uniqueWorkName, policy, request)
        return uniqueWorkName
    }

    fun observeWork(uniqueWorkName: String): Flow<List<WorkInfo>> =
        workManager.getWorkInfosForUniqueWorkFlow(uniqueWorkName)

    /** All song downloads (any state) so the UI can show live progress/failures, not just silence. */
    fun observeAllDownloads(): Flow<List<WorkInfo>> =
        workManager.getWorkInfosByTagFlow(DownloadWorker.DOWNLOAD_TAG)

    /**
     * Every song download as a UI model (artwork, artist, stage, progress), newest first. Entries
     * without a video tag (from older builds) are skipped; [observeAllDownloads] still has them.
     */
    fun observeDownloads(): Flow<List<DownloadItem>> =
        observeAllDownloads().map { infos ->
            infos.sortedByDescending { DownloadTags.enqueuedAtFrom(it.tags) ?: Long.MIN_VALUE }
                .mapNotNull { it.toDownloadItem() }
        }

    fun cancel(videoId: String) {
        workManager.cancelUniqueWork("download_$videoId")
    }

    /** Re-enqueues a failed download with the same metadata (KEEP replaces finished work). */
    fun retry(item: DownloadItem) {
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

    /** Hides one finished (e.g. failed) download entry from the UI. */
    fun dismiss(workId: String) {
        _dismissedIds.update { it + workId }
        prefs.edit().putStringSet(KEY_DISMISSED_IDS, _dismissedIds.value).apply()
    }

    /** Deletes every finished download entry from WorkManager's database, including old failures. */
    fun clearFinished() {
        workManager.pruneWork()
        _dismissedIds.value = emptySet()
        prefs.edit().remove(KEY_DISMISSED_IDS).apply()
    }

    private companion object {
        const val PREFS_NAME = "downloads"
        const val KEY_DISMISSED_IDS = "dismissed_work_ids"
    }
}
