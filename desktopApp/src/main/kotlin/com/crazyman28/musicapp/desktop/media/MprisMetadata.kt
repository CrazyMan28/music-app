package com.crazyman28.musicapp.desktop.media

import com.crazyman28.musicapp.playback.PlaybackUiState

/**
 * What MusicApp tells the Linux desktop (MPRIS `org.mpris.MediaPlayer2.Player`) about the current
 * song, as plain Kotlin values. The D-Bus glue wraps them in variants; keeping the mapping here
 * means it can be tested without a bus.
 *
 * Values follow the MPRIS spec: `mpris:trackid` is a D-Bus object path, `xesam:artist` is a list,
 * `mpris:length` is in microseconds.
 */
object MprisMetadata {
    /** Object path used when nothing is loaded; the spec reserves it for "no track". */
    const val NO_TRACK = "/org/mpris/MediaPlayer2/TrackList/NoTrack"

    /** `PlaybackStatus`: "Playing", "Paused" or "Stopped". */
    fun playbackStatus(state: PlaybackUiState): String = when {
        !state.hasMedia -> "Stopped"
        state.isPlaying -> "Playing"
        else -> "Paused"
    }

    /** The `Metadata` dictionary; empty-valued fields are left out rather than sent blank. */
    fun metadata(state: PlaybackUiState): Map<String, Any> = buildMap {
        put("mpris:trackid", trackId(state.songId))
        if (!state.hasMedia) return@buildMap
        put("xesam:title", state.title.ifBlank { "Unknown song" })
        state.artist.trim().takeIf { it.isNotEmpty() }?.let { put("xesam:artist", listOf(it)) }
        // GNOME/KDE fetch the art themselves; only schemes they can open are worth sending.
        state.artworkUrl?.takeIf { url -> ART_SCHEMES.any { url.startsWith(it, ignoreCase = true) } }
            ?.let { put("mpris:artUrl", it) }
        if (state.durationMs > 0L) put("mpris:length", state.durationMs * 1_000L)
    }

    /** The `mpris:trackid` object path for [songId]. */
    fun trackId(songId: Long?): String = if (songId == null) NO_TRACK else "/com/crazyman28/musicapp/track/$songId"

    /** `Position`, in microseconds. */
    fun positionMicros(state: PlaybackUiState): Long = state.positionMs.coerceAtLeast(0L) * 1_000L

    private val ART_SCHEMES = listOf("https://", "http://", "file://")
}
