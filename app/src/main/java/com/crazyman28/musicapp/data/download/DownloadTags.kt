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
}
