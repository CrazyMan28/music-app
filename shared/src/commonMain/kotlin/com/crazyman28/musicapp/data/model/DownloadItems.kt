package com.crazyman28.musicapp.data.model

/**
 * WorkManager can retain multiple [DownloadItem]s for the same video id (old FAILED plus a
 * newer ENQUEUED/RUNNING attempt). UI maps keyed by video id must prefer the live attempt,
 * otherwise Search/Ask keep showing Failed/Remote and a KEEP enqueue looks like a no-op.
 *
 * [items] must already be newest-first.
 */
fun List<DownloadItem>.bestPerVideoId(): List<DownloadItem> =
    groupBy { it.videoId }.values.map { forVideo ->
        forVideo.firstOrNull { it.isActive }
            ?: forVideo.firstOrNull { it.state == DownloadState.FAILED }
            ?: forVideo.first()
    }
