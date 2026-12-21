package com.crazyman28.musicapp.desktop.media.windows

import com.crazyman28.musicapp.playback.PlaybackUiState

/** The Windows-side values MusicApp derives from its state, kept apart from the COM glue so they can be tested. */
object WindowsMediaMapping {
    /** `MediaPlaybackStatus` for the SMTC: Closed 0, Changing 1, Stopped 2, Playing 3, Paused 4. */
    fun smtcPlaybackStatus(state: PlaybackUiState): Int = when {
        !state.hasMedia -> 0
        state.isPlaying -> 3
        state.isBuffering -> 1
        else -> 4
    }

    /**
     * Whether an audio session is really making sound. A session is "active" as soon as an app opens
     * its audio stream, even while silent (a paused browser tab often keeps one), so the meter must
     * also read above [AUDIBLE_PEAK] - roughly -40 dB, below any music and above dithering noise.
     */
    fun isAudible(sessionState: Int, peak: Float, isSystemSounds: Boolean): Boolean =
        !isSystemSounds && sessionState == AUDIO_SESSION_ACTIVE && peak >= AUDIBLE_PEAK

    /** `AudioSessionState`: Inactive 0, Active 1, Expired 2. */
    const val AUDIO_SESSION_ACTIVE = 1
    const val AUDIBLE_PEAK = 0.01f
}
