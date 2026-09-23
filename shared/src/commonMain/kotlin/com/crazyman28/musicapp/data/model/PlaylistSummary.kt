package com.crazyman28.musicapp.data.model

/** A playlist plus what the UI needs to draw its tile: song count and up to four cover images. */
data class PlaylistSummary(
    val id: Long,
    val name: String,
    val createdAt: Long,
    val songCount: Int,
    val artworkUrls: List<String>,
    val isLiked: Boolean = false,
)
