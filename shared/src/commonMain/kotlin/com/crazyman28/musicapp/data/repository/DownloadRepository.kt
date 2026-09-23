package com.crazyman28.musicapp.data.repository

import com.crazyman28.musicapp.data.model.DownloadItem
import com.crazyman28.musicapp.data.model.SongCandidate
import kotlinx.coroutines.flow.Flow
import kotlinx.coroutines.flow.StateFlow

/** Queues and tracks song downloads. Android's actual runs them through WorkManager; desktop's
 * (Stage D) runs an in-process coroutine job queue - see the project plan. */
interface DownloadRepository {
    val dismissedIds: StateFlow<Set<String>>

    fun startDownload(
        candidate: SongCandidate,
        artist: String,
        targetPlaylistId: Long?,
        appendIfPending: Boolean = false,
    ): String

    fun observeDownloads(): Flow<List<DownloadItem>>
    fun cancel(videoId: String)
    fun retry(item: DownloadItem)
    fun dismiss(workId: String)
    fun clearFinished()
}
