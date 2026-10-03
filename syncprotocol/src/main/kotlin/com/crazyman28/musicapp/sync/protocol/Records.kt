package com.crazyman28.musicapp.sync.protocol

import kotlinx.serialization.Serializable
import kotlinx.serialization.json.Json
import kotlinx.serialization.json.JsonObject

/** The one JSON configuration used on the wire, by hub and clients alike. */
val SyncJson: Json = Json {
    ignoreUnknownKeys = true
    encodeDefaults = true
    explicitNulls = false
}

/**
 * One synced thing: a song, a playlist, a playlist entry, a preference... The hub treats records as
 * opaque last-writer-wins key/value entries, so it never needs to know the app's database schema.
 *
 * [type] + [key] identify the record. [modifiedAt] and [deviceId] decide who wins a conflict (see
 * [RecordVersion]). A deleted record is a tombstone: [deleted] is true and [fields] is empty.
 * [seq] is assigned by the hub when it accepts the record and is how clients page through changes;
 * clients send 0.
 */
@Serializable
data class SyncRecord(
    val type: String,
    val key: String,
    val modifiedAt: Long,
    val deviceId: String,
    val deleted: Boolean = false,
    val fields: JsonObject = JsonObject(emptyMap()),
    val seq: Long = 0,
) {
    val version: RecordVersion get() = RecordVersion(modifiedAt, deviceId)
}

object RecordTypes {
    const val SONG = "song"
    const val PLAYLIST = "playlist"
    const val PLAYLIST_ITEM = "playlist_item"
    const val LABEL = "label"
    const val SONG_LABEL = "song_label"
    const val CHAT_SESSION = "chat_session"
    const val CHAT_MESSAGE = "chat_message"
    const val PREF = "pref"

    val ALL: Set<String> = setOf(SONG, PLAYLIST, PLAYLIST_ITEM, LABEL, SONG_LABEL, CHAT_SESSION, CHAT_MESSAGE, PREF)
}

/** Keys made of several parts (a playlist entry is playlist + song) join them with a separator. */
object RecordKeys {
    private const val SEPARATOR = '\u001F'

    /** "Liked Songs" is a normal playlist locally but must be the same record on every device. */
    const val LIKED_PLAYLIST = "system:liked"

    fun join(vararg parts: String): String {
        require(parts.isNotEmpty()) { "A key needs at least one part" }
        require(parts.none { SEPARATOR in it }) { "A key part must not contain the separator character" }
        return parts.joinToString(SEPARATOR.toString())
    }

    fun split(key: String): List<String> = key.split(SEPARATOR)
}
