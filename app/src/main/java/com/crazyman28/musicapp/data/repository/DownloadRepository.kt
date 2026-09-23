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
import com.crazyman28.musicapp.data.model.SongCandidate
import dagger.hilt.android.qualifiers.ApplicationContext
import javax.inject.Inject
import javax.inject.Singleton
import kotlinx.coroutines.flow.Flow
import kotlinx.coroutines.flow.MutableStateFlow
import kotlinx.coroutines.flow.StateFlow
import kotlinx.coroutines.flow.asStateFlow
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
