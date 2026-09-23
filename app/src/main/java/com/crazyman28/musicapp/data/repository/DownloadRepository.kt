package com.crazyman28.musicapp.data.repository

import android.content.Context
import androidx.work.Data
import androidx.work.ExistingWorkPolicy
import androidx.work.OneTimeWorkRequestBuilder
import androidx.work.WorkInfo
import androidx.work.WorkManager
import androidx.work.workDataOf
import com.crazyman28.musicapp.data.download.DownloadWorker
import com.crazyman28.musicapp.data.model.CandidateSource
import com.crazyman28.musicapp.data.model.DownloadItem
import com.crazyman28.musicapp.data.model.DownloadState
import com.crazyman28.musicapp.data.model.SongCandidate
import dagger.hilt.android.qualifiers.ApplicationContext
import javax.inject.Inject
import javax.inject.Singleton
import kotlinx.coroutines.flow.Flow
import kotlinx.coroutines.flow.map

@Singleton
class DownloadRepository @Inject constructor(
    @ApplicationContext private val context: Context,
) {
    private val workManager = WorkManager.getInstance(context)

    fun startDownload(candidate: SongCandidate, artist: String, targetPlaylistId: Long?): String {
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
            // Tags are persisted with the work, so the Library can render a download card (title,
            // artwork...) even before the worker reports progress or after a process restart.
            .addTag(TAG_DOWNLOAD)
            .addTag(TAG_VIDEO + candidate.videoId)
            .addTag(TAG_TITLE + candidate.title)
            .addTag(TAG_ARTIST + artist)
            .apply { candidate.thumbnailUrl?.let { addTag(TAG_THUMB + it) } }
            .apply { targetPlaylistId?.let { addTag(TAG_PLAYLIST + it) } }
            .build()

        workManager.enqueueUniqueWork(uniqueWorkName, ExistingWorkPolicy.KEEP, request)
        return uniqueWorkName
    }

    fun observeWork(uniqueWorkName: String): Flow<List<WorkInfo>> =
        workManager.getWorkInfosForUniqueWorkFlow(uniqueWorkName)

    /** Every download job WorkManager still knows about (running + recently finished). */
    fun observeDownloads(): Flow<List<DownloadItem>> =
        workManager.getWorkInfosByTagFlow(TAG_DOWNLOAD).map { infos -> infos.mapNotNull { it.toDownloadItem() } }

    fun cancel(videoId: String) {
        workManager.cancelUniqueWork("download_$videoId")
    }

    fun retry(item: DownloadItem) {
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

    /** Removes finished (succeeded/failed/cancelled) jobs from WorkManager's history. */
    fun clearFinished() {
        workManager.pruneWork()
    }

    private fun WorkInfo.toDownloadItem(): DownloadItem? {
        fun tagValue(prefix: String) = tags.firstOrNull { it.startsWith(prefix) }?.removePrefix(prefix)
        val videoId = tagValue(TAG_VIDEO) ?: return null
        val stage = progress.getString(DownloadWorker.KEY_STAGE)
        val percent = progress.getInt(DownloadWorker.KEY_PROGRESS, -1)
        val downloadState = when (state) {
            WorkInfo.State.ENQUEUED, WorkInfo.State.BLOCKED -> DownloadState.QUEUED
            WorkInfo.State.RUNNING -> if (stage == DownloadWorker.STAGE_DOWNLOADING) DownloadState.DOWNLOADING else DownloadState.PREPARING
            WorkInfo.State.SUCCEEDED -> DownloadState.DONE
            WorkInfo.State.FAILED -> DownloadState.FAILED
            WorkInfo.State.CANCELLED -> DownloadState.CANCELLED
        }
        return DownloadItem(
            workId = id.toString(),
            videoId = videoId,
            title = tagValue(TAG_TITLE) ?: videoId,
            artist = tagValue(TAG_ARTIST).orEmpty(),
            thumbnailUrl = tagValue(TAG_THUMB),
            targetPlaylistId = tagValue(TAG_PLAYLIST)?.toLongOrNull(),
            state = downloadState,
            progress = when (downloadState) {
                DownloadState.DOWNLOADING -> percent.takeIf { it >= 0 }?.let { it / 100f }
                DownloadState.DONE -> 1f
                else -> null
            },
            errorMessage = outputData.getString(DownloadWorker.KEY_RESULT_ERROR),
            songId = outputData.getLong(DownloadWorker.KEY_RESULT_SONG_ID, -1L).takeIf { it >= 0L },
        )
    }

    companion object {
        const val TAG_DOWNLOAD = "song_download"
        private const val TAG_VIDEO = "dl_video:"
        private const val TAG_TITLE = "dl_title:"
        private const val TAG_ARTIST = "dl_artist:"
        private const val TAG_THUMB = "dl_thumb:"
        private const val TAG_PLAYLIST = "dl_playlist:"
    }
}
