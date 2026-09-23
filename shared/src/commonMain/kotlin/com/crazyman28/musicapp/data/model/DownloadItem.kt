package com.crazyman28.musicapp.data.model

enum class DownloadState { QUEUED, PREPARING, DOWNLOADING, DONE, FAILED, CANCELLED }

/** UI-facing snapshot of one download job (backed by a WorkManager work item). */
data class DownloadItem(
    val workId: String,
    val videoId: String,
    val title: String,
    val artist: String,
    val thumbnailUrl: String?,
    val targetPlaylistId: Long?,
    val state: DownloadState,
    /** 0..1 while downloading with a known size; null when indeterminate. */
    val progress: Float?,
    val errorMessage: String? = null,
    val songId: Long? = null,
) {
    val isActive: Boolean get() = state == DownloadState.QUEUED || state == DownloadState.PREPARING || state == DownloadState.DOWNLOADING
}
