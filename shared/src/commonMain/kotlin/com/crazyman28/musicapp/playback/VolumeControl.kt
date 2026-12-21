package com.crazyman28.musicapp.playback

import kotlinx.coroutines.flow.MutableStateFlow
import kotlinx.coroutines.flow.StateFlow
import kotlinx.coroutines.flow.asStateFlow

/**
 * The app's own playback volume, 0..100. Only the desktop player has one: on a phone the hardware
 * buttons drive the media stream volume, so Android's [PlaybackManager] does not implement this.
 */
interface VolumeControl {
    val volume: StateFlow<Int>

    fun setVolume(volume: Int)
}

/** A 0..100 volume that clamps whatever it is given. */
class VolumeLevel(initial: Int = MAX) {
    private val _value = MutableStateFlow(initial.coerceIn(0, MAX))
    val value: StateFlow<Int> = _value.asStateFlow()

    fun set(volume: Int) {
        _value.value = volume.coerceIn(0, MAX)
    }

    companion object {
        const val MAX = 100
    }
}
