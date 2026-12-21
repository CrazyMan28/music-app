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
 * - Only a source that was *not already there* when our own playback started pauses us. If the user
 *   presses play in MusicApp while something else is playing, MusicApp is the newcomer and wins,
 *   like on Android - and keeps winning for the whole stretch of playback: a podcast pause or the
 *   gap between two videos is longer than [quietGapMs], and without this the other app's next
 *   sentence would look like a new burst and pause us again. The memory is per stretch: once we
 *   pause or stop, every source is a candidate again.
 * - The OS glue can also mark sources as already there ([markAlreadyPresent]) when it cannot tell
 *   history from news, e.g. right after the setting is turned on or the output device changes.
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
        if (isPlaying && ownPlayingSince == null) {
            ownPlayingSince = nowMs
            // Whatever is still inside a burst right now was here first.
            present.clear()
            bursts.forEach { (source, burst) -> if (nowMs - burst.lastActiveMs < quietGapMs) present += source }
        }
        if (!isPlaying && ownPlayingSince != null) {
            ownPlayingSince = null
            present.clear()
        }
    }

    /**
     * Treats [sourceIds] as already playing before us for the current stretch of our playback, so
     * they never pause us. (While we are paused it changes nothing: whatever is still audible when
     * playback starts counts as present anyway.)
     */
    @Synchronized
    fun markAlreadyPresent(sourceIds: Collection<String>) {
        present += sourceIds.filterNot(isOwnSource)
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
        if (!enabled || sourceId in present || burst.paused || burst.startMs < ownStart || nowMs - burst.startMs < sustainMs) return false
        burst.paused = true
        return true
    }

    /** When our current stretch of playback began; null while paused. */
    private var ownPlayingSince: Long? = null

    private val bursts = mutableMapOf<String, Burst>()

    /** Sources that were there before the current stretch of our playback; they never pause us. */
    private val present = mutableSetOf<String>()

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
