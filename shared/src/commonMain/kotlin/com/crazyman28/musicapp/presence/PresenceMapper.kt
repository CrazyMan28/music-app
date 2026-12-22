package com.crazyman28.musicapp.presence

import com.crazyman28.musicapp.playback.PlaybackUiState
import com.crazyman28.musicapp.ui.common.displayTitle

/** Turns the player's state into what Discord should show. Pure, so every case is unit tested. */
object PresenceMapper {
    /** Discord rejects details/state outside 2..128 characters. */
    private const val MIN_TEXT = 2
    private const val MAX_TEXT = 128

    /** Discord accepts external image URLs up to this length for the large image. */
    private const val MAX_IMAGE_URL = 300

    const val LISTEN_LABEL = "Listen on YouTube Music"

    /** A YouTube video id: 11 characters of the URL-safe base64 alphabet. Imported files have none. */
    private val VIDEO_ID = Regex("[A-Za-z0-9_-]{11}")

    /** Null when nothing is loaded: the player was stopped or never started. */
    fun map(state: PlaybackUiState, nowMs: Long): ListeningActivity? {
        val songId = state.songId ?: return null
        val title = fit(state.displayTitle.ifBlank { state.title }.ifBlank { "Unknown song" })
        val artist = state.artist.trim().ifBlank { "Unknown artist" }
        // A player buffering after a seek or track change is about to play: showing "Paused" for that
        // moment would flicker and spend Discord's small update allowance.
        val paused = !state.isPlaying && !state.isBuffering
        val position = state.positionMs.coerceAtLeast(0L)
        val started = if (paused) null else nowMs - position
        val ends = if (paused || started == null || state.durationMs <= 0L) null else started + state.durationMs
        val listenUrl = listenUrl(state, songId)
        return ListeningActivity(
            trackKey = songId,
            title = title,
            artist = fit(if (paused) "Paused · $artist" else "by $artist"),
            artworkUrl = state.artworkUrl?.trim()?.takeIf { it.startsWith("https://") && it.length <= MAX_IMAGE_URL },
            paused = paused,
            startedAtMs = started,
            endsAtMs = ends,
            buttonLabel = listenUrl?.let { LISTEN_LABEL },
            buttonUrl = listenUrl,
        )
    }

    /** The song on YouTube Music, found by id (not queue index, which can lag after a shuffle or edit). */
    private fun listenUrl(state: PlaybackUiState, songId: Long): String? {
        val videoId = state.queue.firstOrNull { it.id == songId }?.sourceVideoId?.trim() ?: return null
        if (!VIDEO_ID.matches(videoId)) return null
        return "https://music.youtube.com/watch?v=$videoId"
    }

    private fun fit(text: String): String {
        val trimmed = text.trim()
        val padded = if (trimmed.length < MIN_TEXT) "$trimmed ♪" else trimmed
        return if (padded.length <= MAX_TEXT) padded else padded.take(MAX_TEXT - 1).trimEnd() + "…"
    }
}

/** What the controller should do next to make Discord match [PresenceDecider.desired]. */
sealed interface PresenceAction {
    data class Show(val activity: ListeningActivity) : PresenceAction
    data object Clear : PresenceAction
    data object Nothing : PresenceAction
}

/**
 * Decides when Discord needs an update. Discord rate-limits presence updates, and the player ticks
 * its position several times a second, so the elapsed bar is driven by start/end timestamps and only
 * re-sent when it would be visibly wrong: a different song, play/pause, new title, art or button, or a seek
 * (the computed start moved by more than [seekToleranceMs]).
 */
class PresenceDecider(private val seekToleranceMs: Long = 2_000L) {
    var shown: ListeningActivity? = null
        private set

    /** Something may be on Discord that this process didn't put there (a previous run): clear once. */
    private var clearedOnce = false

    fun next(desired: ListeningActivity?): PresenceAction {
        val current = shown
        if (desired == null) {
            if (current == null && clearedOnce) return PresenceAction.Nothing
            return PresenceAction.Clear
        }
        if (current != null && !differs(current, desired)) return PresenceAction.Nothing
        return PresenceAction.Show(desired)
    }

    fun applied(action: PresenceAction) {
        when (action) {
            is PresenceAction.Show -> shown = action.activity
            PresenceAction.Clear -> {
                shown = null
                clearedOnce = true
            }
            PresenceAction.Nothing -> Unit
        }
    }

    /** After a reconnect Discord has nothing; the next state must be sent again. */
    fun forget() {
        shown = null
        clearedOnce = false
    }

    private fun differs(a: ListeningActivity, b: ListeningActivity): Boolean {
        if (a.trackKey != b.trackKey || a.title != b.title || a.artist != b.artist) return true
        if (a.artworkUrl != b.artworkUrl || a.paused != b.paused) return true
        if (a.buttonUrl != b.buttonUrl || a.buttonLabel != b.buttonLabel) return true
        val aStart = a.startedAtMs
        val bStart = b.startedAtMs
        if (aStart == null || bStart == null) return aStart != bStart
        if (kotlin.math.abs(aStart - bStart) > seekToleranceMs) return true
        return a.endsAtMs != b.endsAtMs && (a.endsAtMs == null || b.endsAtMs == null ||
            kotlin.math.abs(a.endsAtMs - b.endsAtMs) > seekToleranceMs)
    }
}
