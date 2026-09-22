package com.crazyman28.musicapp.data.repository

import android.content.Context
import androidx.work.Data
import androidx.work.ExistingWorkPolicy
import androidx.work.OneTimeWorkRequestBuilder
import androidx.work.WorkInfo
import androidx.work.WorkManager
import androidx.work.workDataOf
import com.crazyman28.musicapp.data.download.DownloadWorker
import com.crazyman28.musicapp.data.model.SongCandidate
import dagger.hilt.android.qualifiers.ApplicationContext
import javax.inject.Inject
import javax.inject.Singleton
import kotlinx.coroutines.flow.Flow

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
            .addTag(DownloadWorker.DOWNLOAD_TAG)
            .build()

        workManager.enqueueUniqueWork(uniqueWorkName, ExistingWorkPolicy.KEEP, request)
        return uniqueWorkName
    }

    fun observeWork(uniqueWorkName: String): Flow<List<WorkInfo>> =
        workManager.getWorkInfosForUniqueWorkFlow(uniqueWorkName)

    /** All song downloads (any state) so the UI can show live progress/failures, not just silence. */
    fun observeAllDownloads(): Flow<List<WorkInfo>> =
        workManager.getWorkInfosByTagFlow(DownloadWorker.DOWNLOAD_TAG)
}
