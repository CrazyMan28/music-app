package com.crazyman28.musicapp.desktop.media

import com.crazyman28.musicapp.playback.PlaybackManager

/**
 * A transport command from outside the window: a keyboard media key, a headset button, the Windows
 * media overlay, the GNOME/KDE media widget or the tray menu. Every OS integration turns its own
 * events into these, so what each button does is decided in one place.
 */
enum class MediaCommand {
    PLAY,
    PAUSE,
    PLAY_PAUSE,
    NEXT,
    PREVIOUS,
    STOP,
    ;

    /**
     * Runs the command on [playback]. PLAY and PAUSE are idempotent (a headset that sends "play" to an
     * already-playing app must not pause it), unlike PLAY_PAUSE which always flips.
     */
    fun applyTo(playback: PlaybackManager) {
        val playing = playback.state.value.isPlaying
        when (this) {
            PLAY -> if (!playing) playback.togglePlayPause()
            // Stop pauses: a stray Stop key must not throw away the queue.
            PAUSE, STOP -> if (playing) playback.togglePlayPause()
            PLAY_PAUSE -> playback.togglePlayPause()
            NEXT -> playback.skipNext()
            PREVIOUS -> playback.skipPrevious()
        }
    }

    companion object {
        /**
         * Windows `SystemMediaTransportControlsButton` values (Play = 0 ... Previous = 7) to commands;
         * buttons the app never enables (record, fast-forward, channel up...) map to null.
         */
        fun fromSmtcButton(button: Int): MediaCommand? = when (button) {
            0 -> PLAY
            1 -> PAUSE
            2 -> STOP
            6 -> NEXT
            7 -> PREVIOUS
            else -> null
        }

        /** Windows virtual-key codes of the keyboard media keys (VK_MEDIA_*), for the fallback key hook. */
        fun fromWindowsVirtualKey(vk: Int): MediaCommand? = when (vk) {
            VK_MEDIA_PLAY_PAUSE -> PLAY_PAUSE
            VK_MEDIA_NEXT_TRACK -> NEXT
            VK_MEDIA_PREV_TRACK -> PREVIOUS
            VK_MEDIA_STOP -> STOP
            // Volume keys are deliberately absent: Windows owns the system volume.
            else -> null
        }

        const val VK_MEDIA_NEXT_TRACK = 0xB0
        const val VK_MEDIA_PREV_TRACK = 0xB1
        const val VK_MEDIA_STOP = 0xB2
        const val VK_MEDIA_PLAY_PAUSE = 0xB3
    }
}
