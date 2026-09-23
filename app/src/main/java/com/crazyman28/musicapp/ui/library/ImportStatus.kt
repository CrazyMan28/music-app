package com.crazyman28.musicapp.ui.library

import androidx.work.WorkInfo
import com.crazyman28.musicapp.data.download.DownloadTags
import com.crazyman28.musicapp.data.spotify.SpotifyImportWorker

/** One Spotify upload, as shown in the Library's import card. */
data class ImportStatus(
    val id: String,
    val isRunning: Boolean,
    val message: String,
    /** Songs that couldn't be matched (at most the first 20). */
    val notFound: List<String>,
    val isError: Boolean,
)

/** The most relevant import to show: a running one, else the newest finished one. */
fun List<WorkInfo>.toImportStatus(dismissedIds: Set<String>): ImportStatus? {
    val visible = filterNot { it.id.toString() in dismissedIds || it.state == WorkInfo.State.CANCELLED }
    val info = visible.firstOrNull { it.state == WorkInfo.State.RUNNING }
        ?: visible.firstOrNull { !it.state.isFinished }
        ?: visible.maxByOrNull { DownloadTags.enqueuedAtFrom(it.tags) ?: 0L }
        ?: return null
    return when (info.state) {
        WorkInfo.State.SUCCEEDED -> {
            val out = info.outputData
            val queued = out.getInt(SpotifyImportWorker.KEY_QUEUED, 0)
            val playlists = out.getInt(SpotifyImportWorker.KEY_PLAYLIST_COUNT, 0)
            val missing = out.getInt(SpotifyImportWorker.KEY_NOT_FOUND_COUNT, 0)
            ImportStatus(
                id = info.id.toString(),
                isRunning = false,
                message = importDoneMessage(queued, playlists, missing),
                notFound = out.getString(SpotifyImportWorker.KEY_NOT_FOUND).orEmpty()
                    .lines().filter { it.isNotBlank() },
                isError = false,
            )
        }
        WorkInfo.State.FAILED -> ImportStatus(
            id = info.id.toString(),
            isRunning = false,
            message = info.outputData.getString(SpotifyImportWorker.KEY_ERROR) ?: "Import failed.",
            notFound = emptyList(),
            isError = true,
        )
        else -> {
            val done = info.progress.getInt(SpotifyImportWorker.KEY_DONE, 0)
            val total = info.progress.getInt(SpotifyImportWorker.KEY_TOTAL, 0)
            ImportStatus(
                id = info.id.toString(),
                isRunning = true,
                message = if (total > 0) "Finding songs... $done of $total" else "Starting import...",
                notFound = emptyList(),
                isError = false,
            )
        }
    }
}

internal fun importDoneMessage(queued: Int, playlists: Int, missing: Int): String {
    val songs = if (queued == 1) "1 song" else "$queued songs"
    val lists = if (playlists == 1) "1 playlist" else "$playlists playlists"
    val base = "Imported $songs into $lists. They're downloading below."
    return if (missing > 0) "$base $missing couldn't be found." else base
}
