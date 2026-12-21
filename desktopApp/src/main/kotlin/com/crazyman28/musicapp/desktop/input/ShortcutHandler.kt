package com.crazyman28.musicapp.desktop.input

import com.crazyman28.musicapp.playback.PlaybackManager
import com.crazyman28.musicapp.playback.VolumeControl

/** Carries out a [ShortcutAction] against the player and the window. */
class ShortcutHandler(
    private val playback: PlaybackManager,
    private val volume: VolumeControl?,
    private val onFocusSearch: () -> Unit,
    private val onToggleMiniPlayer: () -> Unit,
) {
    fun handle(action: ShortcutAction) {
        when (action) {
            ShortcutAction.TOGGLE_PLAY -> playback.togglePlayPause()
            ShortcutAction.NEXT -> playback.skipNext()
            ShortcutAction.PREVIOUS -> playback.skipPrevious()
            ShortcutAction.SEEK_FORWARD -> seekBy(KeyboardShortcuts.SEEK_STEP_MS)
            ShortcutAction.SEEK_BACK -> seekBy(-KeyboardShortcuts.SEEK_STEP_MS)
            ShortcutAction.VOLUME_UP -> stepVolume(up = true)
            ShortcutAction.VOLUME_DOWN -> stepVolume(up = false)
            ShortcutAction.FOCUS_SEARCH -> onFocusSearch()
            ShortcutAction.TOGGLE_MINI_PLAYER -> onToggleMiniPlayer()
        }
    }

    private fun seekBy(deltaMs: Long) {
        val state = playback.state.value
        if (!state.hasMedia) return
        playback.seekTo(KeyboardShortcuts.seekTarget(state.positionMs, state.durationMs, deltaMs))
    }

    private fun stepVolume(up: Boolean) {
        val control = volume ?: return
        control.setVolume(KeyboardShortcuts.steppedVolume(control.volume.value, up))
    }
}
