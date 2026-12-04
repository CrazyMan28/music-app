package com.crazyman28.musicapp.sync

import com.crazyman28.musicapp.sync.protocol.SyncJson
import java.io.File
import kotlinx.serialization.Serializable
import kotlinx.serialization.encodeToString

/**
 * The hub this device is paired with, including the credentials it uses. Stored in secure
 * preferences as JSON; [toString] never prints the token.
 */
@Serializable
data class HubConnection(
    val hubId: String,
    val kind: String,
    val name: String,
    /** SHA-256 of the hub's TLS certificate: the only certificate this device will accept. */
    val fingerprint: String,
    /** `host:port` candidates, tried together; the app does not care which network it is on. */
    val addresses: List<String>,
    val deviceId: String,
    val deviceToken: String,
    /** The address that worked last time, tried first. */
    val lastGoodAddress: String? = null,
    /** True on the computer that hosts the hub itself and is a client of its own hub; such a connection is managed by the host switch, not by pairing. */
    val isLocalHost: Boolean = false,
) {
    override fun toString() = "HubConnection(hubId=$hubId, kind=$kind, name=$name, deviceId=$deviceId, deviceToken=<redacted>)"

    fun toJson(): String = SyncJson.encodeToString(this)

    companion object {
        fun fromJson(json: String?): HubConnection? =
            json?.let { runCatching { SyncJson.decodeFromString<HubConnection>(it) }.getOrNull() }
    }
}

/**
 * How far this device has read the hub's change log. Tagged with the database it was made for
 * ([epoch]) and the hub ([hubId]): a restored or wiped database, or a different hub, must not reuse
 * a cursor, or it would skip changes.
 */
@Serializable
data class SyncCursor(val epoch: String, val hubId: String, val seq: Long) {
    fun toJson(): String = SyncJson.encodeToString(this)

    companion object {
        fun fromJson(json: String?): SyncCursor? =
            json?.let { runCatching { SyncJson.decodeFromString<SyncCursor>(it) }.getOrNull() }
    }
}

/** Where the connection and cursor are persisted (secure preferences in the app, memory in tests). */
interface SyncCredentialStore {
    var connectionJson: String?
    var cursorJson: String?
}

class InMemorySyncCredentialStore : SyncCredentialStore {
    override var connectionJson: String? = null
    override var cursorJson: String? = null
}

/** User-controlled sync behaviour. */
data class SyncPolicy(
    /** Download audio only on an unmetered connection (Wi-Fi, Ethernet). Records and uploads are unaffected. */
    val wifiOnly: Boolean = true,
)

fun interface NetworkPolicy {
    fun isMetered(): Boolean

    /**
     * False where the platform cannot tell a metered connection from any other (desktop computers), so the
     * "Wi-Fi only" setting would do nothing and the screen should not offer it.
     */
    val detectsMeteredNetworks: Boolean get() = true

    companion object {
        val Unmetered: NetworkPolicy = object : NetworkPolicy {
            override fun isMetered() = false
            override val detectsMeteredNetworks = false
        }
    }
}

/** Where downloaded audio lives; differs per platform. */
fun interface MusicLibraryPaths {
    fun musicDir(): File
}

/** What a sync pass accomplished, for the UI. */
data class SyncSummary(
    val recordsPulled: Int = 0,
    val recordsPushed: Int = 0,
    val audioDownloaded: Int = 0,
    val audioUploaded: Int = 0,
    /** Songs known from other devices whose audio has not been fetched yet (offline, metered or failed). */
    val waitingForAudio: Int = 0,
    /** Local edits that lost to a newer edit from another device. */
    val conflictsLost: Int = 0,
    /**
     * How far this device's clock is ahead of the hub's (negative: behind), measured during the pass, or null
     * when it could not be measured. Edits are ordered by timestamp, so a wrong clock makes this device's edits
     * lose to older ones (behind) or be capped (ahead); the screen warns about it.
     */
    val clockSkewMs: Long? = null,
)

sealed interface SyncOutcome {
    data class Success(val summary: SyncSummary) : SyncOutcome

    data object NotConnected : SyncOutcome

    /** The hub could not be reached on any address. Normal when away from home; the next pass retries. */
    data class Offline(val message: String) : SyncOutcome

    /** The hub no longer recognises this device (it was removed from the hub). */
    data object Revoked : SyncOutcome

    data class Failed(val message: String) : SyncOutcome
}

sealed interface PairResult {
    data class Success(val connection: HubConnection) : PairResult

    /** [message] is written for the user. */
    data class Failure(val message: String) : PairResult
}
