package com.crazyman28.musicapp.playback

import androidx.media3.common.Player
import com.crazyman28.musicapp.data.db.SongEntity

data class PlaybackUiState(
    val connected: Boolean = false,
    val songId: Long? = null,
    val title: String = "",
    val artist: String = "",
    val artworkUrl: String? = null,
    val isPlaying: Boolean = false,
    val isBuffering: Boolean = false,
    val positionMs: Long = 0L,
    val durationMs: Long = 0L,
    val shuffleEnabled: Boolean = false,
    val repeatMode: Int = Player.REPEAT_MODE_OFF,
    val queue: List<SongEntity> = emptyList(),
    val currentIndex: Int = 0,
    /** Set when the player couldn't play the current song (e.g. missing file, unsupported format). */
    val errorMessage: String? = null,
) {
    val hasMedia: Boolean get() = songId != null
    val progress: Float get() = if (durationMs > 0) (positionMs.toFloat() / durationMs).coerceIn(0f, 1f) else 0f
}
