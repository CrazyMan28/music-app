package com.crazyman28.musicapp.ui.library

import androidx.work.WorkInfo
import com.crazyman28.musicapp.data.download.DownloadWorker

data class DownloadStatus(
    val id: String,
    val title: String,
    val percent: Int?,
    val errorMessage: String?,
    val isRunning: Boolean,
)

/** Maps active WorkManager jobs to display state; drops finished/succeeded jobs (the song is just in the list by then). */
fun List<WorkInfo>.toDownloadStatuses(): List<DownloadStatus> =
    filter { it.state == WorkInfo.State.RUNNING || it.state == WorkInfo.State.ENQUEUED || it.state == WorkInfo.State.FAILED }
        .map { info ->
            val title = info.progress.getString(DownloadWorker.KEY_TITLE)
                ?: info.outputData.getString(DownloadWorker.KEY_TITLE)
                ?: "song"
            DownloadStatus(
                id = info.id.toString(),
                title = title,
                percent = info.progress.getInt(DownloadWorker.KEY_PROGRESS_PERCENT, -1).takeIf { it >= 0 },
                errorMessage = if (info.state == WorkInfo.State.FAILED) {
                    info.outputData.getString(DownloadWorker.KEY_RESULT_ERROR) ?: "Download failed"
                } else {
                    null
                },
                isRunning = info.state == WorkInfo.State.RUNNING || info.state == WorkInfo.State.ENQUEUED,
            )
        }
