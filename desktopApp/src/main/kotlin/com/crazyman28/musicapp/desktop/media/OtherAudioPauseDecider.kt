package com.crazyman28.musicapp.desktop.media

/**
 * Decides when MusicApp should pause because another app started playing sound - what Android
 * audio focus does for YouTube Music, done by hand on desktops that have no such thing.
 *
 * The OS glue (Windows audio sessions, Linux MPRIS players) only reports samples: "source X is / is
 * not making sound at time T". The rules live here so they can be tested without an audio stack:
 *
 * - A source must be active for [sustainMs] before it counts, so notification dings, a UI click or
 *   a one-second preview never stop the music.
 * - Short silences inside one burst (between two songs, a quiet intro) of less than [quietGapMs]
 *   keep it the same burst; a burst triggers at most one pause.
 * - Only a burst that started after our own playback started pauses us. If the user presses play
 *   in MusicApp while something else is already playing, MusicApp is the newcomer and wins, just
 *   like on Android.
 * - Our own sources ([isOwnSource]) never count.
 */
class OtherAudioPauseDecider(
    private val isOwnSource: (String) -> Boolean,
    private val sustainMs: Long = DEFAULT_SUSTAIN_MS,
    private val quietGapMs: Long = DEFAULT_QUIET_GAP_MS,
) {
    /** The "Pause when another app plays sound" setting. */
    @Volatile var enabled: Boolean = true

    /** Reports whether MusicApp itself is playing. */
    @Synchronized
    fun onOwnPlayback(isPlaying: Boolean, nowMs: Long) {
        if (isPlaying && ownPlayingSince == null) ownPlayingSince = nowMs
        if (!isPlaying) ownPlayingSince = null
    }

    /** Reports one sample for [sourceId]; true means "pause MusicApp now". */
    @Synchronized
    fun onSample(sourceId: String, active: Boolean, nowMs: Long): Boolean {
        if (!active || isOwnSource(sourceId)) return false
        val previous = bursts[sourceId]
        val burst = if (previous == null || nowMs - previous.lastActiveMs >= quietGapMs) Burst(startMs = nowMs) else previous
        burst.lastActiveMs = nowMs
        bursts[sourceId] = burst

        val ownStart = ownPlayingSince ?: return false
        if (!enabled || burst.paused || burst.startMs < ownStart || nowMs - burst.startMs < sustainMs) return false
        burst.paused = true
        return true
    }

    /** When our current stretch of playback began; null while paused. */
    private var ownPlayingSince: Long? = null

    private val bursts = mutableMapOf<String, Burst>()

    /** One stretch of sound from another source. */
    private class Burst(val startMs: Long) {
        var lastActiveMs: Long = startMs
        var paused: Boolean = false
    }

    companion object {
        const val DEFAULT_SUSTAIN_MS = 1_000L
        const val DEFAULT_QUIET_GAP_MS = 600L
    }
}
