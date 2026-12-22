package com.crazyman28.musicapp.presence

/**
 * Exactly what [NativeDiscordBridge] hands Discord's Social SDK for one [ListeningActivity], as plain
 * values, so the layout is unit tested without the native library. It matches the desktop IPC payload
 * (DiscordIpcTransport) and the PC app, so a song looks the same on Discord from every device.
 */
internal data class PresenceFields(
    val details: String,
    val state: String,
    val largeImage: String,
    val largeText: String,
    val smallImage: String?,
    val smallText: String?,
    /** Epoch ms, or 0 for none (paused). */
    val startMs: Long,
    /** Epoch ms, or 0 for none (paused, or the length is unknown). */
    val endMs: Long,
    val buttonLabel: String?,
    val buttonUrl: String?,
) {
    companion object {
        /** The Rich Presence art asset uploaded in the Developer Portal (docs/discord-setup.md). */
        const val LOGO_ASSET = "musicapp_logo"

        fun of(activity: ListeningActivity): PresenceFields {
            val art = activity.artworkUrl
            val hasButton = !activity.buttonLabel.isNullOrBlank() && !activity.buttonUrl.isNullOrBlank()
            return PresenceFields(
                details = activity.title,
                state = activity.artist,
                largeImage = art ?: LOGO_ASSET,
                largeText = activity.title,
                // With the cover as the big picture, the app logo goes in the corner.
                smallImage = if (art != null) LOGO_ASSET else null,
                smallText = if (art != null) "MusicApp" else null,
                startMs = activity.startedAtMs ?: 0L,
                endMs = activity.endsAtMs ?: 0L,
                buttonLabel = if (hasButton) activity.buttonLabel else null,
                buttonUrl = if (hasButton) activity.buttonUrl else null,
            )
        }
    }
}
