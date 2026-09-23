package com.crazyman28.musicapp.data.model

data class SongAlternate(
    val title: String,
    val artist: String,
)

data class SongQuery(
    val title: String,
    val artist: String,
    val alternates: List<SongAlternate>,
    val searchQuery: String,
) {
    /** Broadened queries to try if the primary search comes back empty, mirroring MusicPicker's fallback chain. */
    fun fallbackQueries(): List<String> =
        alternates.map { "${it.title} ${it.artist}".trim() }.filter { it.isNotBlank() }
}
