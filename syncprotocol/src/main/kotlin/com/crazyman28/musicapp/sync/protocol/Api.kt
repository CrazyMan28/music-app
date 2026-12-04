package com.crazyman28.musicapp.sync.protocol

import kotlinx.serialization.Serializable

object HubKind {
    /** A PC running the app and hosting sync for the user's other devices. */
    const val PC = "pc"

    /** The standalone headless relay on a server or VM. */
    const val RELAY = "relay"

    fun isValid(kind: String) = kind == PC || kind == RELAY
}

/** What `GET /v1/info` says; needs no credentials so a client can probe an address. */
@Serializable
data class HubInfo(
    val hubId: String,
    val kind: String,
    val name: String,
    val protocol: Int,
    val serverTime: Long,
)

@Serializable
data class PairRequest(
    val token: String,
    val deviceName: String,
    val platform: String,
) {
    override fun toString() = "PairRequest(token=<redacted>, deviceName=$deviceName, platform=$platform)"
}

@Serializable
data class PairResponse(
    val deviceId: String,
    val deviceToken: String,
    val hubId: String,
    val hubName: String,
) {
    override fun toString() = "PairResponse(deviceId=$deviceId, deviceToken=<redacted>, hubId=$hubId, hubName=$hubName)"
}

@Serializable
data class ChangesResponse(
    val records: List<SyncRecord>,
    /** Pass this as `since` on the next pull. */
    val nextSeq: Long,
    val hasMore: Boolean,
    /**
     * Reserved: the hub is telling the device it can no longer trust its cursor (for example after
     * the hub purged old tombstones) and must do a full pull (since=0), treating the hub as the
     * truth for anything it has not edited itself. The current hub never purges, so never sets it,
     * but clients must honour it so purging can be added later.
     */
    val resetRequired: Boolean = false,
)

@Serializable
data class PushRequest(val records: List<SyncRecord>)

object PushStatus {
    const val ACCEPTED = "accepted"

    /** Another device's newer version already won; [PushResult.winner] carries it. */
    const val SUPERSEDED = "superseded"
}

@Serializable
data class PushResult(
    val type: String,
    val key: String,
    val status: String,
    val winner: SyncRecord? = null,
)

@Serializable
data class PushResponse(
    val results: List<PushResult>,
    /** Blob names ("<videoId>.<ext>") the hub knows about from song records but does not have yet. */
    val needBlobs: List<String> = emptyList(),
)

@Serializable
data class ApiError(val error: String, val message: String)

/** The `audio` field of a song record: describes the file that goes with it. */
@Serializable
data class SongAudio(
    val ext: String,
    val bytes: Long,
    val sha256: String,
)

/** Audio files are stored as `<videoId>.<ext>`; names come off the network, so they are validated hard. */
object BlobNames {
    private val VIDEO_ID = Regex("[A-Za-z0-9_-]{6,32}")
    private val EXTENSION = Regex("[a-z0-9]{2,5}")
    private val SHA256 = Regex("[0-9a-f]{64}")

    fun of(videoId: String, ext: String): String {
        require(VIDEO_ID.matches(videoId)) { "Invalid video id" }
        require(EXTENSION.matches(ext)) { "Invalid extension" }
        return "$videoId.$ext"
    }

    /** Splits a blob name into (videoId, extension), or null when it is anything but a plain safe name. */
    fun parse(name: String): Pair<String, String>? {
        val dot = name.lastIndexOf('.')
        if (dot <= 0) return null
        val videoId = name.substring(0, dot)
        val ext = name.substring(dot + 1)
        return if (VIDEO_ID.matches(videoId) && EXTENSION.matches(ext)) videoId to ext else null
    }

    fun isValidSha256(value: String) = SHA256.matches(value)
}
