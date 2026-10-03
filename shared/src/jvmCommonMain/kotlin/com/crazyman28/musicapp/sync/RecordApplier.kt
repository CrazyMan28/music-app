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
import com.crazyman28.musicapp.sync.protocol.BlobNames
import com.crazyman28.musicapp.sync.protocol.RecordKeys
import com.crazyman28.musicapp.sync.protocol.RecordTypes
import com.crazyman28.musicapp.sync.protocol.SongAudio
import com.crazyman28.musicapp.sync.protocol.SyncJson
import java.io.File
import kotlinx.serialization.json.JsonObject

internal sealed interface ApplyResult {
    /** Written to the local tables; [fingerprint] describes the row as it now is. */
    data class Applied(val fingerprint: String) : ApplyResult

    /** Cannot be applied yet (a song or playlist it needs has not arrived, or its audio could not be fetched). Retried later. */
    data object Pending : ApplyResult

    /** Not something this version can use (an unknown or malformed record from another app version). */
    data object Ignored : ApplyResult
}

/**
 * Writes records from the hub into the app's tables, and deletes what the hub says is deleted.
 *
 * Everything goes through the app's own repositories where they exist (deleting a song also deletes
 * its file; the liked playlist is created the way the app creates it), so the UI's cached state stays
 * correct. Records that depend on others (a playlist entry needs its playlist and song) report
 * [ApplyResult.Pending] instead of failing.
 */
internal class RecordApplier(
    private val db: AppDatabase,
    private val playlistRepository: PlaylistRepository,
    private val appPreferences: AppPreferences,
    private val mapper: RecordMapper,
    private val syncedPreferences: SyncedPreferences,
    private val musicPaths: MusicLibraryPaths,
    private val index: BlobIndex,
    private val now: () -> Long,
) {
    /** [fetchAudio] downloads a song's audio, or returns null when that is not possible right now (offline, metered, missing on the hub). */
    suspend fun apply(
        type: String,
        key: String,
        fields: JsonObject,
        fetchAudio: suspend (videoId: String, audio: SongAudio) -> File?,
    ): ApplyResult {
        val outcome = when (type) {
            RecordTypes.SONG -> applySong(key, fields, fetchAudio)
            RecordTypes.PLAYLIST -> applyPlaylist(key, fields)
            RecordTypes.PLAYLIST_ITEM -> applyPlaylistItem(key, fields)
            RecordTypes.LABEL -> applyLabel(key, fields)
            RecordTypes.SONG_LABEL -> applySongLabel(key, fields)
            RecordTypes.CHAT_SESSION -> applyChatSession(key, fields)
            RecordTypes.CHAT_MESSAGE -> applyChatMessage(key, fields)
            RecordTypes.PREF -> applyPref(key, fields)
            else -> Step.Ignore
        }
        return when (outcome) {
            Step.Done -> ApplyResult.Applied(mapper.readOne(RecordId(type, key))?.fingerprint.orEmpty())
            Step.Wait -> ApplyResult.Pending
            Step.Ignore -> ApplyResult.Ignored
        }
    }

    suspend fun applyDelete(type: String, key: String) {
        when (type) {
            RecordTypes.SONG -> db.songDao().findBySourceVideoId(key)?.let {
                playlistRepository.deleteSongAndFile(it) // the row, its playlist entries and its audio file
                db.syncDao().deleteBlob(key)
            }
            RecordTypes.PLAYLIST -> mapper.playlistByKey(key)?.let { playlistRepository.deletePlaylist(it.id) }
            RecordTypes.PLAYLIST_ITEM -> {
                val parts = RecordKeys.split(key)
                val playlist = parts.getOrNull(0)?.let { mapper.playlistByKey(it) }
                val song = parts.getOrNull(1)?.let { db.songDao().findBySourceVideoId(it) }
                if (playlist != null && song != null) db.playlistSongCrossRefDao().removeSongFromPlaylist(playlist.id, song.id)
            }
            RecordTypes.LABEL -> db.labelDao().findByName(key)?.let { db.labelDao().delete(it.id) }
            RecordTypes.SONG_LABEL -> {
                val parts = RecordKeys.split(key)
                val label = parts.getOrNull(0)?.let { db.labelDao().findByName(it) }
                val song = parts.getOrNull(1)?.let { db.songDao().findBySourceVideoId(it) }
                if (label != null && song != null) db.labelDao().removeSongLabel(song.id, label.id)
            }
            RecordTypes.CHAT_SESSION -> db.syncDao().deleteChatSessionBySyncId(key)
            RecordTypes.CHAT_MESSAGE -> db.syncDao().deleteChatMessageBySyncId(key)
            // Preferences are never deleted: another device's default is not an instruction to reset this one.
        }
    }

    private enum class Step { Done, Wait, Ignore }

    private suspend fun applySong(videoId: String, f: JsonObject, fetchAudio: suspend (String, SongAudio) -> File?): Step {
        val title = f.string("title") ?: return Step.Ignore
        val artist = f.string("artist") ?: ""
        val audio = decodeAudio(f) ?: return Step.Ignore
        if (BlobNames.parse("$videoId.${audio.ext}") == null) return Step.Ignore
        val durationMs = f.long("durationMs") ?: 0L
        val thumbnailUrl = f.string("thumbnailUrl")

        val existing = db.songDao().findBySourceVideoId(videoId)
        val existingFile = existing?.let { mapper.songFile(it) }
        // Keep audio this device already has. Otherwise take a matching file from the music folder, or download it.
        val file = existingFile ?: adoptFromDisk(videoId, audio) ?: fetchAudio(videoId, audio) ?: return Step.Wait

        if (existing == null) {
            db.songDao().insert(
                SongEntity(
                    title = title,
                    artist = artist,
                    sourceVideoId = videoId,
                    localUri = file.toURI().toString(),
                    durationMs = durationMs,
                    addedAt = f.long("addedAt") ?: now(),
                    thumbnailUrl = thumbnailUrl,
                    sourceFormat = audio.ext,
                ),
            )
        } else {
            // A duration of 0 means "not known yet" on the other device; never replace a known one with it.
            db.syncDao().updateSongMetadata(existing.id, title, artist, if (durationMs > 0) durationMs else existing.durationMs, thumbnailUrl)
            if (existingFile == null) db.syncDao().updateSongFile(existing.id, file.toURI().toString(), audio.ext)
        }
        return Step.Done
    }

    private suspend fun adoptFromDisk(videoId: String, audio: SongAudio): File? {
        val file = File(musicPaths.musicDir(), "$videoId.${audio.ext}")
        return file.takeIf { it.isFile && index.sha256(videoId, audio.ext, it).equals(audio.sha256, ignoreCase = true) }
    }

    private fun decodeAudio(f: JsonObject): SongAudio? =
        f["audio"]?.let { runCatching { SyncJson.decodeFromJsonElement(SongAudio.serializer(), it) }.getOrNull() }

    private suspend fun applyPlaylist(key: String, f: JsonObject): Step {
        val name = f.string("name") ?: return Step.Ignore
        if (key == RecordKeys.LIKED_PLAYLIST) {
            playlistRepository.likedPlaylistIdOrCreate() // created the same way the app creates it
            return Step.Done
        }
        val existing = db.syncDao().playlistBySyncId(key)
        when {
            existing != null -> if (existing.name != name) db.playlistDao().rename(existing.id, name)
            else -> {
                val adoptable = findAdoptablePlaylist(name)
                if (adoptable != null) {
                    adopt(adoptable, key)
                } else {
                    db.playlistDao().insert(PlaylistEntity(name = name, createdAt = f.long("createdAt") ?: now(), syncId = key))
                }
            }
        }
        return Step.Done
    }

    /**
     * Two devices that each made a playlist with the same name before ever syncing should end up with
     * one playlist (the same thing the Spotify and backup importers do), not two. Only a local
     * playlist that has never been pushed qualifies: its state is still "new and dirty".
     */
    private suspend fun findAdoptablePlaylist(name: String): PlaylistEntity? {
        val likedId = appPreferences.likedPlaylistId
        return db.playlistDao().getAllOnce()
            .filter { it.id != likedId && it.syncId != null && it.name.equals(name, ignoreCase = true) }
            .filter { playlist ->
                val state = db.syncDao().state(RecordTypes.PLAYLIST, playlist.syncId!!)
                state != null && state.dirty && !state.deleted
            }
            .minByOrNull { it.createdAt }
    }

    private suspend fun adopt(playlist: PlaylistEntity, newKey: String) {
        val oldKey = playlist.syncId!!
        db.syncDao().setPlaylistSyncId(playlist.id, newKey)
        // The old identity was never known to the hub: forget it and its entries; they are re-detected under the new key.
        db.syncDao().deleteState(RecordTypes.PLAYLIST, oldKey)
        val prefix = RecordKeys.join(oldKey, "")
        db.syncDao().deleteStatesWithKeyPrefix(RecordTypes.PLAYLIST_ITEM, prefix, prefix.length)
    }

    private suspend fun applyPlaylistItem(key: String, f: JsonObject): Step {
        val parts = RecordKeys.split(key)
        if (parts.size != 2) return Step.Ignore
        val playlist = mapper.playlistByKey(parts[0]) ?: return Step.Wait
        val song = db.songDao().findBySourceVideoId(parts[1]) ?: return Step.Wait
        db.syncDao().upsertPlaylistItem(
            PlaylistSongCrossRef(playlist.id, song.id, f.int("position") ?: 0, f.long("addedAt") ?: now()),
        )
        return Step.Done
    }

    private suspend fun applyLabel(key: String, f: JsonObject): Step {
        val name = f.string("name") ?: return Step.Ignore
        if (db.labelDao().findByName(key) == null) db.labelDao().insert(LabelEntity(name = name, createdAt = f.long("createdAt") ?: now()))
        return Step.Done
    }

    private suspend fun applySongLabel(key: String, f: JsonObject): Step {
        val parts = RecordKeys.split(key)
        if (parts.size != 2) return Step.Ignore
        val label = db.labelDao().findByName(parts[0]) ?: return Step.Wait
        val song = db.songDao().findBySourceVideoId(parts[1]) ?: return Step.Wait
        db.labelDao().addSongLabel(SongLabelCrossRef(song.id, label.id, f.long("addedAt") ?: now()))
        return Step.Done
    }

    private suspend fun applyChatSession(key: String, f: JsonObject): Step {
        val title = f.string("title") ?: return Step.Ignore
        val existing = db.syncDao().chatSessionBySyncId(key)
        if (existing == null) {
            val created = f.long("createdAt") ?: now()
            db.chatSessionDao().insert(ChatSessionEntity(title = title, createdAt = created, updatedAt = f.long("updatedAt") ?: created, syncId = key))
        } else {
            db.chatSessionDao().updateTitle(existing.id, title, f.long("updatedAt") ?: existing.updatedAt)
        }
        return Step.Done
    }

    private suspend fun applyChatMessage(key: String, f: JsonObject): Step {
        val sessionKey = f.string("sessionKey") ?: return Step.Ignore
        val role = f.string("role") ?: return Step.Ignore
        val content = f.string("content") ?: return Step.Ignore
        val session = db.syncDao().chatSessionBySyncId(sessionKey) ?: return Step.Wait
        // Messages never change once written, so an existing one needs no update.
        if (db.syncDao().chatMessageBySyncId(key) == null) {
            db.chatMessageDao().insert(
                ChatMessageEntity(
                    sessionId = session.id,
                    role = role,
                    content = content,
                    toolCallsJson = f.string("toolCallsJson"),
                    toolCallId = f.string("toolCallId"),
                    toolName = f.string("toolName"),
                    createdAt = f.long("createdAt") ?: now(),
                    syncId = key,
                ),
            )
        }
        return Step.Done
    }

    private fun applyPref(key: String, f: JsonObject): Step {
        if (key !in SyncedPreferences.KEYS) return Step.Ignore
        val value = f.string("value") ?: return Step.Ignore
        syncedPreferences.apply(key, value)
        return Step.Done
    }
}
