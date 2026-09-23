package com.crazyman28.musicapp.data.download

/**
 * Encodes download metadata into WorkManager tags. Unlike progress/output data, tags are always
 * present on a WorkInfo - even when the worker failed before its body ever ran.
 */
object DownloadTags {
    private const val TITLE_PREFIX = "title:"
    private const val ENQUEUED_AT_PREFIX = "enqueued_at:"

    fun titleTag(title: String): String = TITLE_PREFIX + title

    fun enqueuedAtTag(epochMillis: Long): String = ENQUEUED_AT_PREFIX + epochMillis

    fun titleFrom(tags: Set<String>): String? =
        tags.firstOrNull { it.startsWith(TITLE_PREFIX) }
            ?.removePrefix(TITLE_PREFIX)
            ?.takeIf { it.isNotBlank() }

    fun enqueuedAtFrom(tags: Set<String>): Long? =
        tags.firstOrNull { it.startsWith(ENQUEUED_AT_PREFIX) }
            ?.removePrefix(ENQUEUED_AT_PREFIX)
            ?.toLongOrNull()

    // Extra metadata so download cards can show artwork/artist and support retry even before
    // the worker has reported anything (or after a process restart).
    private const val VIDEO_PREFIX = "video:"
    private const val ARTIST_PREFIX = "artist:"
    private const val THUMB_PREFIX = "thumb:"
    private const val PLAYLIST_PREFIX = "playlist:"

    fun videoTag(videoId: String): String = VIDEO_PREFIX + videoId
    fun artistTag(artist: String): String = ARTIST_PREFIX + artist
    fun thumbnailTag(url: String): String = THUMB_PREFIX + url
    fun playlistTag(playlistId: Long): String = PLAYLIST_PREFIX + playlistId

    fun videoIdFrom(tags: Set<String>): String? = valueOf(tags, VIDEO_PREFIX)?.takeIf { it.isNotBlank() }
    fun artistFrom(tags: Set<String>): String? = valueOf(tags, ARTIST_PREFIX)
    fun thumbnailFrom(tags: Set<String>): String? = valueOf(tags, THUMB_PREFIX)?.takeIf { it.isNotBlank() }
    fun playlistIdFrom(tags: Set<String>): Long? = valueOf(tags, PLAYLIST_PREFIX)?.toLongOrNull()

    private fun valueOf(tags: Set<String>, prefix: String): String? =
        tags.firstOrNull { it.startsWith(prefix) }?.removePrefix(prefix)
}
