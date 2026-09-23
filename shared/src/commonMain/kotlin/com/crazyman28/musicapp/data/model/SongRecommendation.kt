package com.crazyman28.musicapp.data.model

/** One AI-suggested song with the model's short explanation of why it fits the request. */
data class SongRecommendation(
    val title: String,
    val artist: String,
    val reason: String,
) {
    fun toSongQuery(): SongQuery = SongQuery(
        title = title,
        artist = artist,
        alternates = emptyList(),
        searchQuery = listOf(title, artist).filter { it.isNotBlank() }.joinToString(" "),
    )
}

/** A full AI discovery answer: a one-line framing of the vibe plus the suggested songs. */
data class AiRecommendations(
    val summary: String,
    val songs: List<SongRecommendation>,
)
