package com.crazyman28.musicapp.data.model

/**
 * Opaque "where to continue" marker for paged search. It remembers which source produced the
 * previous page so later pages come from the same place (the YouTube API and on-device search
 * don't share page tokens).
 *
 * Public (not internal) because its constructor/fields are used from `:app`'s repository layer,
 * which lives in a different Gradle module than this class. Consumers should still treat it as
 * opaque and only pass it back into search calls, not inspect its fields.
 */
class SearchCursor(
    val query: String,
    val youtubePageToken: String? = null,
    val newPipePage: Any? = null,
)

/** One page of song results; [next] is null when there's nothing more to load. */
data class SearchPage(
    val candidates: List<SongCandidate>,
    val next: SearchCursor?,
)
