package com.crazyman28.musicapp.data.model

/**
 * Opaque "where to continue" marker for paged search. It remembers which source produced the
 * previous page so later pages come from the same place (the YouTube API and on-device search
 * don't share page tokens).
 */
class SearchCursor internal constructor(
    internal val query: String,
    internal val youtubePageToken: String? = null,
    internal val newPipePage: Any? = null,
)

/** One page of song results; [next] is null when there's nothing more to load. */
data class SearchPage(
    val candidates: List<SongCandidate>,
    val next: SearchCursor?,
)
