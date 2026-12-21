package com.crazyman28.musicapp.sync

import com.crazyman28.musicapp.data.db.AppDatabase
import com.crazyman28.musicapp.data.db.ChatMessageEntity
import com.crazyman28.musicapp.data.db.ChatSessionEntity
import com.crazyman28.musicapp.data.db.LabelEntity
import com.crazyman28.musicapp.data.db.PlaylistEntity
import com.crazyman28.musicapp.data.db.PlaylistSongCrossRef
import com.crazyman28.musicapp.data.db.SongEntity
import com.crazyman28.musicapp.data.db.SongLabelCrossRef
import com.crazyman28.musicapp.data.repository.PlaylistRepository
import com.crazyman28.musicapp.data.settings.AppPreferences
import com.crazyman28.musicapp.data.settings.LibrarySort
import com.crazyman28.musicapp.data.settings.ThemeMode
import com.crazyman28.musicapp.sync.protocol.BlobNames
import com.crazyman28.musicapp.sync.protocol.RecordKeys
import com.crazyman28.musicapp.sync.protocol.RecordTypes
import java.io.File
import java.net.URI
import java.security.MessageDigest
import kotlinx.serialization.json.JsonObject
import kotlinx.serialization.json.JsonPrimitive
import kotlinx.serialization.json.buildJsonObject
import kotlinx.serialization.json.put

/** Identifies one synced record. */
data class RecordId(val type: String, val key: String)

/**
 * One local row as a sync record. [fields] is exactly what goes on the wire (a song's `audio` lacks
 * only its hash, which is added when pushing). [naturalTs] is the row's own creation time: a row that
 * has never been synced is stamped with it, so seeding a new device with an old library does not
 * make that library look newer than edits made elsewhere in the meantime.
 */
internal class LocalRow(val fields: JsonObject, val naturalTs: Long) {
    /** Changes whenever any synced field changes. Compared with the one stored at the last sync to find local edits. */
    val fingerprint: String = fingerprintOf(fields)
}

internal fun fingerprintOf(fields: JsonObject): String =
    MessageDigest.getInstance("SHA-256").digest(fields.toString().toByteArray()).take(16).joinToString("") { "%02x".format(it) }

/**
 * The synced local state. [skipped] are records that exist locally but cannot be described right
 * now (a song whose audio file is missing): they are neither pushed nor treated as deleted.
 */
internal class Snapshot(val rows: Map<RecordId, LocalRow>, val skipped: Set<RecordId>)

/**
 * The preferences that sync. This is an allowlist on purpose: API keys and anything device specific
 * (which on-device AI model is installed, the local id of the liked playlist, notification
 * permission) are never read or written here.
 */
class SyncedPreferences(private val prefs: AppPreferences) {
    fun read(): Map<String, String> = buildMap {
        prefs.accent.value?.let { put(ACCENT, it) }
        put(LIBRARY_SORT, prefs.librarySort.value.name)
        put(ARTWORK_BACKDROP, prefs.artworkBackdrop.value.toString())
        put(RECENT_SEARCHES, prefs.recentSearches.value.joinToString(LIST_SEPARATOR))
        put(RECENT_PROMPTS, prefs.recentPrompts.value.joinToString(LIST_SEPARATOR))
        put(THEME_MODE, prefs.themeMode.value.name)
        put(DISCORD_PRESENCE, prefs.discordPresenceEnabled.value.toString())
    }

    /** Applies a value from another device through the setters, so the UI's flows update. Unknown keys and bad values are ignored. */
    fun apply(key: String, value: String) {
        when (key) {
            ACCENT -> if (value.isNotBlank()) prefs.setAccent(value)
            LIBRARY_SORT -> LibrarySort.entries.firstOrNull { it.name == value }?.let(prefs::setLibrarySort)
            ARTWORK_BACKDROP -> value.toBooleanStrictOrNull()?.let(prefs::setArtworkBackdrop)
            RECENT_SEARCHES -> prefs.setRecentSearches(value.split(LIST_SEPARATOR).filter { it.isNotBlank() })
            RECENT_PROMPTS -> prefs.setRecentPrompts(value.split(LIST_SEPARATOR).filter { it.isNotBlank() })
            THEME_MODE -> ThemeMode.entries.firstOrNull { it.name == value }?.let(prefs::setThemeMode)
            // Only the wish to share syncs. Whether this device is signed in to Discord ("discord_linked")
            // stays local, so turning sharing on elsewhere never shows anything until this device connects.
            DISCORD_PRESENCE -> value.toBooleanStrictOrNull()?.let(prefs::setDiscordPresenceEnabled)
        }
    }

    companion object {
        const val ACCENT = "accent"
        const val LIBRARY_SORT = "library_sort"
        const val ARTWORK_BACKDROP = "artwork_backdrop"
        const val RECENT_SEARCHES = "recent_searches"
        const val RECENT_PROMPTS = "recent_prompts"

        /** Added in sync protocol 2. Older apps ignore pref keys they don't know, so these are safe to send them. */
        const val THEME_MODE = "theme_mode"
        const val DISCORD_PRESENCE = "discord_presence"
        private const val LIST_SEPARATOR = "\u001F"

        val KEYS: List<String> = listOf(ACCENT, LIBRARY_SORT, ARTWORK_BACKDROP, RECENT_SEARCHES, RECENT_PROMPTS, THEME_MODE, DISCORD_PRESENCE)

        /**
         * What a preference holds on a fresh install. A value equal to its default is not a choice the
         * user made, so it must not compete with a value another device's user did choose.
         */
        private val DEFAULTS = mapOf(
            LIBRARY_SORT to LibrarySort.RECENT.name,
            ARTWORK_BACKDROP to "true",
            RECENT_SEARCHES to "",
            RECENT_PROMPTS to "",
            THEME_MODE to ThemeMode.SYSTEM.name,
            DISCORD_PRESENCE to "false",
        )

        fun isDefault(key: String, value: String): Boolean = DEFAULTS[key] == value
    }
}

/**
 * Translates between the app's tables and sync records. [snapshot] reads everything once for change
 * detection; [readOne] re-reads a single record after it was applied so its fingerprint reflects the
 * local row. Both go through the same builders, so a record that was just applied never looks like a
 * local edit (a test checks the two agree for every record).
 */
internal class RecordMapper(
    private val db: AppDatabase,
    private val prefs: AppPreferences,
    private val syncedPreferences: SyncedPreferences,
    private val now: () -> Long = System::currentTimeMillis,
) {
    suspend fun snapshot(): Snapshot {
        val rows = LinkedHashMap<RecordId, LocalRow>()
        val skipped = HashSet<RecordId>()

        val songKeyById = HashMap<Long, String>()
        for (song in db.songDao().getAllOnce()) {
            if (!isSyncable(song)) continue
            songKeyById[song.id] = song.sourceVideoId
            val id = RecordId(RecordTypes.SONG, song.sourceVideoId)
            val file = songFile(song)
            if (file == null) skipped += id else rows[id] = songRow(song, file)
        }

        val likedId = prefs.likedPlaylistId
        val playlistKeyById = HashMap<Long, String>()
        for (playlist in db.playlistDao().getAllOnce()) {
            val isLiked = playlist.id == likedId
            val key = if (isLiked) RecordKeys.LIKED_PLAYLIST else playlist.syncId ?: continue
            playlistKeyById[playlist.id] = key
            rows[RecordId(RecordTypes.PLAYLIST, key)] = playlistRow(playlist, isLiked)
        }

        for (item in db.syncDao().allPlaylistItems()) {
            val playlistKey = playlistKeyById[item.playlistId] ?: continue
            val songKey = songKeyById[item.songId] ?: continue
            rows[RecordId(RecordTypes.PLAYLIST_ITEM, RecordKeys.join(playlistKey, songKey))] = itemRow(item)
        }

        val labelKeyById = HashMap<Long, String>()
        for (label in db.labelDao().getAll()) {
            val key = labelKey(label.name)
            val id = RecordId(RecordTypes.LABEL, key)
            if (id in rows) continue // "Gym" and "gym" are one label as far as sync is concerned
            labelKeyById[label.id] = key
            rows[id] = labelRow(label)
        }
        for (ref in db.syncDao().allSongLabels()) {
            val labelKey = labelKeyById[ref.labelId] ?: continue
            val songKey = songKeyById[ref.songId] ?: continue
            rows[RecordId(RecordTypes.SONG_LABEL, RecordKeys.join(labelKey, songKey))] = songLabelRow(ref)
        }

        val sessionKeyById = HashMap<Long, String>()
        for (session in db.syncDao().allChatSessions()) {
            val key = session.syncId ?: continue
            sessionKeyById[session.id] = key
            rows[RecordId(RecordTypes.CHAT_SESSION, key)] = sessionRow(session)
        }
        for (message in db.syncDao().allChatMessages()) {
            val key = message.syncId ?: continue
            val sessionKey = sessionKeyById[message.sessionId] ?: continue
            rows[RecordId(RecordTypes.CHAT_MESSAGE, key)] = messageRow(message, sessionKey)
        }

        for ((key, value) in syncedPreferences.read()) {
            rows[RecordId(RecordTypes.PREF, key)] = prefRow(key, value)
        }
        return Snapshot(rows, skipped)
    }

    /** The current local form of one record, or null if there is no such row (or no audio file for a song). */
    suspend fun readOne(id: RecordId): LocalRow? = when (id.type) {
        RecordTypes.SONG -> db.songDao().findBySourceVideoId(id.key)?.let { song -> songFile(song)?.let { songRow(song, it) } }
        RecordTypes.PLAYLIST -> playlistByKey(id.key)?.let { playlistRow(it, id.key == RecordKeys.LIKED_PLAYLIST) }
        RecordTypes.PLAYLIST_ITEM -> {
            val (playlistKey, songKey) = RecordKeys.split(id.key).let { it.getOrNull(0) to it.getOrNull(1) }
            val playlist = playlistKey?.let { playlistByKey(it) }
            val song = songKey?.let { db.songDao().findBySourceVideoId(it) }
            if (playlist != null && song != null) db.syncDao().playlistItem(playlist.id, song.id)?.let(::itemRow) else null
        }
        RecordTypes.LABEL -> db.labelDao().findByName(id.key)?.let(::labelRow)
        RecordTypes.SONG_LABEL -> {
            val (labelKey, songKey) = RecordKeys.split(id.key).let { it.getOrNull(0) to it.getOrNull(1) }
            val label = labelKey?.let { db.labelDao().findByName(it) }
            val song = songKey?.let { db.songDao().findBySourceVideoId(it) }
            if (label != null && song != null) db.syncDao().songLabel(song.id, label.id)?.let(::songLabelRow) else null
        }
        RecordTypes.CHAT_SESSION -> db.syncDao().chatSessionBySyncId(id.key)?.let(::sessionRow)
        RecordTypes.CHAT_MESSAGE -> db.syncDao().chatMessageBySyncId(id.key)?.let { message ->
            val session = db.chatSessionDao().findById(message.sessionId)?.syncId
            session?.let { messageRow(message, it) }
        }
        RecordTypes.PREF -> syncedPreferences.read()[id.key]?.let { prefRow(id.key, it) }
        else -> null
    }

    /** The local playlist for a record key: the liked playlist for the fixed key, otherwise by sync id. */
    suspend fun playlistByKey(key: String): PlaylistEntity? =
        if (key == RecordKeys.LIKED_PLAYLIST) prefs.likedPlaylistId?.let { db.playlistDao().findById(it) } else db.syncDao().playlistBySyncId(key)

    fun songFile(song: SongEntity): File? =
        runCatching { File(URI(song.localUri)) }.getOrNull()?.takeIf { it.isFile }

    /** Only songs whose id and format make a valid file name can sync; anything else stays local. */
    fun isSyncable(song: SongEntity): Boolean = BlobNames.parse("${song.sourceVideoId}.${song.sourceFormat}") != null

    // ---- row builders: the single definition of what is synced for each kind of record ----------------

    private fun songRow(song: SongEntity, file: File) = LocalRow(
        buildJsonObject {
            put("title", song.title)
            put("artist", song.artist)
            song.thumbnailUrl?.let { put("thumbnailUrl", it) }
            put("durationMs", song.durationMs)
            put("addedAt", song.addedAt)
            put("audio", buildJsonObject { put("ext", song.sourceFormat); put("bytes", file.length()) })
        },
        song.addedAt,
    )

    private fun playlistRow(playlist: PlaylistEntity, isLiked: Boolean) = LocalRow(
        buildJsonObject {
            // The liked playlist keeps one name everywhere, whatever it was called locally.
            put("name", if (isLiked) PlaylistRepository.LIKED_SONGS_NAME else playlist.name)
            put("createdAt", playlist.createdAt)
        },
        playlist.createdAt,
    )

    /**
     * A preference has no creation time. A default stamps as 0 and loses to any real choice; a value the
     * user chose stamps as "now" the first time it is seen, so it beats another device's untouched defaults
     * (otherwise the winner would be decided by a coin toss between device ids).
     */
    private fun prefRow(key: String, value: String) =
        LocalRow(buildJsonObject { put("value", value) }, if (SyncedPreferences.isDefault(key, value)) 0L else now())

    private fun itemRow(item: PlaylistSongCrossRef) =
        LocalRow(buildJsonObject { put("position", item.position); put("addedAt", item.addedAt) }, item.addedAt)

    private fun labelRow(label: LabelEntity) =
        LocalRow(buildJsonObject { put("name", label.name); put("createdAt", label.createdAt) }, label.createdAt)

    private fun songLabelRow(ref: SongLabelCrossRef) = LocalRow(buildJsonObject { put("addedAt", ref.addedAt) }, ref.addedAt)

    private fun sessionRow(session: ChatSessionEntity) = LocalRow(
        buildJsonObject {
            put("title", session.title)
            put("createdAt", session.createdAt)
            put("updatedAt", session.updatedAt)
        },
        session.createdAt,
    )

    private fun messageRow(message: ChatMessageEntity, sessionKey: String) = LocalRow(
        buildJsonObject {
            put("sessionKey", sessionKey)
            put("role", message.role)
            put("content", message.content)
            message.toolCallsJson?.let { put("toolCallsJson", it) }
            message.toolCallId?.let { put("toolCallId", it) }
            message.toolName?.let { put("toolName", it) }
            put("createdAt", message.createdAt)
        },
        message.createdAt,
    )

    companion object {
        fun labelKey(name: String): String = name.trim().lowercase()

        /** Records that depend on others are applied after what they depend on. */
        fun dependencyRank(type: String): Int = when (type) {
            RecordTypes.SONG, RecordTypes.PREF -> 0
            RecordTypes.PLAYLIST, RecordTypes.LABEL, RecordTypes.CHAT_SESSION -> 1
            else -> 2 // playlist_item, song_label, chat_message
        }
    }
}

internal fun JsonObject.string(name: String): String? = (this[name] as? JsonPrimitive)?.takeIf { it.isString }?.content
internal fun JsonObject.long(name: String): Long? = (this[name] as? JsonPrimitive)?.content?.toLongOrNull()
internal fun JsonObject.int(name: String): Int? = (this[name] as? JsonPrimitive)?.content?.toIntOrNull()
