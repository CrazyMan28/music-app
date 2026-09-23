package com.crazyman28.musicapp.playback

data class PlaybackUiState(
    val connected: Boolean = false,
    val songId: Long? = null,
    val title: String = "",
    val artist: String = "",
    val isPlaying: Boolean = false,
    val positionMs: Long = 0L,
    val durationMs: Long = 0L,
    /** Set when the player couldn't play the current song (e.g. missing file, unsupported format). */
    val errorMessage: String? = null,
)
