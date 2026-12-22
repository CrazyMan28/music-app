package com.crazyman28.musicapp.presence

import kotlinx.coroutines.flow.StateFlow

/**
 * What the user's Discord profile shows while a song is loaded: "Listening to <title>", the artist,
 * the artwork, a "Listen on YouTube Music" button when the song came from YouTube, and - while
 * playing - an elapsed/remaining bar. [startedAtMs]/[endsAtMs] are wall-clock
 * epoch milliseconds and are null while paused (Discord would otherwise keep counting).
 */
data class ListeningActivity(
    /** Identifies the track, so a change of song is never mistaken for a seek. */
    val trackKey: Long,
    val title: String,
    val artist: String,
    /** A public https image for the large picture, or null to use the uploaded app logo. */
    val artworkUrl: String?,
    val paused: Boolean,
    val startedAtMs: Long?,
    val endsAtMs: Long?,
    /** A button under the status that opens the song for whoever looks at it, or null for none. */
    val buttonLabel: String? = null,
    /** Where [buttonLabel] leads: a public https link. Set together with [buttonLabel]. */
    val buttonUrl: String? = null,
)

/** Where Discord stands on this device, in words the Settings screen can show. */
sealed interface DiscordStatus {
    /** This build has no Discord App ID (see docs/discord-setup.md). */
    data object NotConfigured : DiscordStatus

    /** Discord can't be used here at all, for [reason] (no SDK in this build, unsupported OS...). */
    data class Unavailable(val reason: String) : DiscordStatus

    /** Not linked, or the user disconnected. Nothing is sent. */
    data object Disconnected : DiscordStatus

    data object Connecting : DiscordStatus

    /** Linked and talking to Discord. [userName] is shown when Discord told us who is signed in. */
    data class Connected(val userName: String?) : DiscordStatus

    /** Linked, but Discord isn't reachable right now (not running, logged out, an SDK error). */
    data class Problem(val message: String) : DiscordStatus
}

/**
 * One platform's way of talking to Discord: the local Discord client over its official IPC socket
 * on desktop, the Discord Social SDK on Android. Implementations must never throw from these calls
 * for an ordinary connection problem - they report it through [status] instead (a refused update is
 * the one exception, see [setActivity]) - and must never block
 * for long, since they are called while music is playing. [DiscordPresenceController] still guards
 * every call, so a bug here cannot reach playback.
 */
interface DiscordPresenceTransport {
    val status: StateFlow<DiscordStatus>

    /** True when connecting means an account sign-in (Android), false when it just means "use the Discord app" (desktop). */
    val connectSignsIn: Boolean

    /**
     * Opens (or keeps) the connection. [interactive] is true when the user pressed Connect: Android
     * may then open Discord or a browser to sign in. When false (app start), only a silent reconnect
     * with what is already stored is attempted. Calling it while connected does nothing.
     */
    suspend fun connect(interactive: Boolean)

    /**
     * Shows [activity]. Throws when Discord answered that it did not take it (a rate limit, a dropped
     * request): the controller then still counts it as not shown and sends it again a little later.
     */
    suspend fun setActivity(activity: ListeningActivity)

    suspend fun clearActivity()

    /** Clears what is showing and closes the connection, keeping the sign-in for next time. */
    suspend fun stop()

    /** [stop], then forgets the sign-in: this device is no longer linked. */
    suspend fun unlink()

    /** App exit: clear what is showing and release the connection, quickly and best effort. */
    fun shutdown()
}

/**
 * Thrown by [DiscordPresenceTransport.setActivity] when Discord answered that it did not take the
 * update. [retryable]: Discord says the same update may work later (a rate limit, network trouble);
 * otherwise sending it again cannot help.
 */
class PresenceUpdateRejected(message: String, val retryable: Boolean) : Exception(message)
