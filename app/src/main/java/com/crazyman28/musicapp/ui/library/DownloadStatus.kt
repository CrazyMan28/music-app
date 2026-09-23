package com.crazyman28.musicapp.ui.library

import androidx.work.WorkInfo
import com.crazyman28.musicapp.data.download.DownloadTags
import com.crazyman28.musicapp.data.download.DownloadWorker

data class DownloadStatus(
    val id: String,
    val title: String,
    val percent: Int?,
    val errorMessage: String?,
    val isRunning: Boolean,
    /** When the download was requested; null for entries created by an older app build. */
    val enqueuedAtMillis: Long?,
)

/** Maps active WorkManager jobs to display state; drops finished/succeeded jobs (the song is just in the list by then). */
fun List<WorkInfo>.toDownloadStatuses(dismissedIds: Set<String> = emptySet()): List<DownloadStatus> =
    filter { it.state == WorkInfo.State.RUNNING || it.state == WorkInfo.State.ENQUEUED || it.state == WorkInfo.State.FAILED }
        .filterNot { it.id.toString() in dismissedIds }
        .map { info ->
            val enqueuedAt = DownloadTags.enqueuedAtFrom(info.tags)
            DownloadStatus(
                id = info.id.toString(),
                title = downloadTitle(
                    progressTitle = info.progress.getString(DownloadWorker.KEY_TITLE),
                    outputTitle = info.outputData.getString(DownloadWorker.KEY_TITLE),
                    tags = info.tags,
                ),
                percent = info.progress.getInt(DownloadWorker.KEY_PROGRESS_PERCENT, -1).takeIf { it >= 0 },
                errorMessage = if (info.state == WorkInfo.State.FAILED) {
                    downloadFailureMessage(
                        reportedError = info.outputData.getString(DownloadWorker.KEY_RESULT_ERROR),
                        enqueuedAtMillis = enqueuedAt,
                    )
                } else {
                    null
                },
                isRunning = info.state == WorkInfo.State.RUNNING || info.state == WorkInfo.State.ENQUEUED,
                enqueuedAtMillis = enqueuedAt,
            )
        }
        .sortedByDescending { it.enqueuedAtMillis ?: Long.MIN_VALUE }

internal fun downloadTitle(progressTitle: String?, outputTitle: String?, tags: Set<String>): String =
    progressTitle?.takeIf { it.isNotBlank() }
        ?: outputTitle?.takeIf { it.isNotBlank() }
        ?: DownloadTags.titleFrom(tags)
        ?: "Unknown song"

/**
 * The worker's own error when it reported one. Otherwise the worker never got to run its body
 * (WorkManager couldn't create or start it), so say that instead of a bare "Download failed".
 */
internal fun downloadFailureMessage(reportedError: String?, enqueuedAtMillis: Long?): String = when {
    !reportedError.isNullOrBlank() -> reportedError
    enqueuedAtMillis == null ->
        "Failed in an older version of the app (no details were recorded). Dismiss it and try again."
    else ->
        "The download never started - the background worker failed before it could run, so no " +
            "error was reported. Check logcat (tags DownloadWorker, WM-WorkerWrapper)."
}
