package com.crazyman28.musicapp.data.sync

import kotlinx.coroutines.flow.StateFlow

/** What kind of device the hub runs on. Only used to word the screen ("your computer" vs "your relay"). */
enum class SyncHostKind { PC, RELAY }

/** The hub this device syncs with. */
data class SyncConnectionInfo(
    val hubName: String,
    val kind: SyncHostKind,
    /** True on the computer that hosts the hub itself: it syncs with its own hub and cannot join another. */
    val isLocalHost: Boolean = false,
)

/** Why the last attempt did not finish, written for the user. */
sealed interface SyncProblem {
    /** The hub could not be reached: normal away from home, retried automatically. */
    data class Offline(val message: String) : SyncProblem

    /** The hub no longer knows this device (it was removed there). Needs the user to connect again. */
    data object Revoked : SyncProblem

    data class Failed(val message: String) : SyncProblem
}

data class SyncStatus(
    val running: Boolean = false,
    /** What a running pass is doing right now. */
    val phase: String? = null,
    /** Epoch millis of the last pass that finished without a problem. */
    val lastSuccessAt: Long? = null,
    val problem: SyncProblem? = null,
    /** Songs other devices have that this one has not downloaded yet (offline, metered or still pending). */
    val waitingForAudio: Int = 0,
    /** This device's clock minus the hub's, in milliseconds, when it could be measured (positive: this device is ahead). */
    val clockSkewMs: Long? = null,
) {
    /** True when the clock is far enough off to change which edit wins. */
    val clockLooksWrong: Boolean get() = clockSkewMs != null && kotlin.math.abs(clockSkewMs) > CLOCK_WARNING_MS

    companion object {
        const val CLOCK_WARNING_MS = 2 * 60 * 1000L
    }
}

sealed interface ConnectResult {
    data class Connected(val connection: SyncConnectionInfo) : ConnectResult

    /** [message] is written for the user. */
    data class Failed(val message: String) : ConnectResult
}

/**
 * What the sync screen needs from the sync system. The engine behind it is plain JVM code shared by
 * Android and desktop (see `DefaultSyncController`); keeping this boundary in common code lets the
 * screen stay platform independent.
 */
interface SyncController {
    /** The hub this device is paired with, or null when sync is not set up. */
    val connection: StateFlow<SyncConnectionInfo?>

    val status: StateFlow<SyncStatus>

    /** Whether this device can tell Wi-Fi from mobile data, so "download songs on Wi-Fi only" means something. False on computers. */
    val supportsWifiOnly: Boolean get() = true

    /** Pairs with the hub described by a pairing link (scanned from a QR code or pasted), then syncs. */
    suspend fun connect(linkText: String): ConnectResult

    /** Forgets the hub. Songs, playlists and everything else on this device stay exactly as they are. */
    suspend fun disconnect()

    /** Starts a pass now, whatever the automatic sync setting. Returns immediately. */
    fun syncNow()
}
