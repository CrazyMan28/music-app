package com.crazyman28.musicapp.data.backup

import kotlinx.serialization.Serializable
import kotlinx.serialization.json.Json

/**
 * Portable library backup: songs (by YouTube video id, so they can be re-downloaded), playlists
 * with their order, and which playlist is "Liked Songs". Audio files are not included - importing
 * re-downloads anything missing, which keeps the file tiny and shareable.
 */
@Serializable
data class LibraryBackup(
    val format: String = FORMAT,
    val version: Int = VERSION,
    val exportedAt: Long = 0L,
    val songs: List<BackupSong> = emptyList(),
    val playlists: List<BackupPlaylist> = emptyList(),
) {
    companion object {
        const val FORMAT = "music-app-library"
        const val VERSION = 1
    }
}

@Serializable
data class BackupSong(
    val videoId: String,
    val title: String,
    val artist: String = "",
    val thumbnailUrl: String? = null,
    val durationMs: Long = 0L,
    val addedAt: Long = 0L,
)

@Serializable
data class BackupPlaylist(
    val name: String,
    val liked: Boolean = false,
    val createdAt: Long = 0L,
    /** Song video ids in playlist order. */
    val videoIds: List<String> = emptyList(),
)

/** What importing a backup will do, given which songs are already on this device. */
data class ImportPlan(
    /** Playlists to create or merge into, each with its songs in order. */
    val playlists: List<BackupPlaylist>,
    /** Songs in the backup that are already downloaded here. */
    val alreadyHere: Set<String>,
    /** Songs to download (with the first playlist each should land in, if any). */
    val toDownload: List<BackupSong>,
)

object LibraryBackupCodec {

    private val json = Json {
        prettyPrint = true
        ignoreUnknownKeys = true
        isLenient = true
        encodeDefaults = true
    }

    fun encode(backup: LibraryBackup): String = json.encodeToString(LibraryBackup.serializer(), backup)

    /** Parses a backup, or returns null if the text isn't one of ours (or has nothing in it). */
    fun decode(text: String): LibraryBackup? {
        val backup = runCatching { json.decodeFromString(LibraryBackup.serializer(), text) }.getOrNull() ?: return null
        if (backup.format != LibraryBackup.FORMAT) return null
        val songs = backup.songs.filter { it.videoId.isNotBlank() }.distinctBy { it.videoId }
        val playlists = backup.playlists.filter { it.name.isNotBlank() || it.liked }
        if (songs.isEmpty() && playlists.isEmpty()) return null
        return backup.copy(songs = songs, playlists = playlists)
    }

    fun plan(backup: LibraryBackup, localVideoIds: Set<String>): ImportPlan {
        val known = backup.songs.associateBy { it.videoId }
        val playlists = backup.playlists.map { p -> p.copy(videoIds = p.videoIds.filter { it in known }.distinct()) }
        return ImportPlan(
            playlists = playlists,
            alreadyHere = backup.songs.map { it.videoId }.filter { it in localVideoIds }.toSet(),
            toDownload = backup.songs.filter { it.videoId !in localVideoIds },
        )
    }
}
