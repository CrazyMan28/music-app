package com.crazyman28.musicapp.data.localimport

import com.crazyman28.musicapp.data.db.SongDao
import com.crazyman28.musicapp.data.db.SongEntity
import java.io.File
import java.security.MessageDigest
import kotlin.coroutines.cancellation.CancellationException
import kotlinx.coroutines.Dispatchers
import kotlinx.coroutines.withContext

/** What a drop did, for the snackbar. */
data class LocalImportResult(
    val imported: Int = 0,
    val alreadyInLibrary: Int = 0,
    val failed: Int = 0,
    val notAudio: Int = 0,
) {
    /** One line for the snackbar, e.g. "Added 3 songs · 1 already in your library". */
    val message: String get() = when {
        imported == 0 && failed == 0 && alreadyInLibrary == 0 -> "No audio files found"
        imported == 0 && failed == 0 -> "Already in your library"
        else -> buildList {
            add(if (imported == 1) "Added 1 song" else "Added $imported songs")
            if (alreadyInLibrary > 0) add("$alreadyInLibrary already in your library")
            if (failed > 0) add("$failed couldn't be added")
        }.joinToString(" · ")
    }
}

/**
 * Adds audio files from the computer to the library, the desktop counterpart of a download:
 * the file is copied into the app's music folder (so deleting the song in the app never deletes
 * the user's original, and moving the original never breaks the library) and gets a song row.
 *
 * Songs are keyed by a hash of their content ("local-" + 26 hex digits). That fits the sync blob
 * name rules, so a dropped song syncs like a downloaded one, and dropping the same file twice -
 * even from two folders - adds it once.
 */
class LocalLibraryImporter(
    private val songDao: SongDao,
    private val musicDir: () -> File,
    private val now: () -> Long = System::currentTimeMillis,
) {
    suspend fun import(dropped: List<File>): LocalImportResult = withContext(Dispatchers.IO) {
        val collected = LocalAudioFiles.collect(dropped)
        var imported = 0
        var already = 0
        var failed = 0
        collected.audio.forEach { file ->
            when (runCatching { importOne(file) }.getOrElse { Outcome.FAILED }) {
                Outcome.IMPORTED -> imported++
                Outcome.ALREADY -> already++
                Outcome.FAILED -> failed++
            }
        }
        LocalImportResult(imported = imported, alreadyInLibrary = already, failed = failed, notAudio = collected.skipped)
    }

    private enum class Outcome { IMPORTED, ALREADY, FAILED }

    /**
     * Copies one file in and adds its row. Nothing is left in the music folder when that fails: the
     * `.import-part` temp always goes, and the copy goes unless it is the file of a song that is in
     * the library. Two drops of the same song at once (two windows, or the same file twice in one
     * drop racing on the unique sourceVideoId index) end as "already in your library", not an error.
     */
    private suspend fun importOne(file: File): Outcome {
        val key = KEY_PREFIX + sha256Hex(file).take(HASH_CHARS)
        if (songDao.findBySourceVideoId(key) != null) return Outcome.ALREADY
        val ext = file.extension.lowercase()
        val target = File(musicDir(), "$key.$ext")
        val temp = File(target.parentFile, ".$key.$ext.import-part")
        val uri = target.toURI().toString()
        var saved = false
        try {
            file.copyTo(temp, overwrite = true)
            if (!temp.renameTo(target)) temp.copyTo(target, overwrite = true)
            val (title, artist) = LocalAudioFiles.titleAndArtist(file)
            try {
                songDao.insert(
                    SongEntity(
                        title = title,
                        artist = artist,
                        sourceVideoId = key,
                        localUri = uri,
                        // Filled in by the player the first time the song plays.
                        durationMs = 0L,
                        addedAt = now(),
                        thumbnailUrl = null,
                        sourceFormat = ext,
                    ),
                )
            } catch (t: Throwable) {
                if (t is CancellationException) throw t
                // Lost a race with another import of the same content: that one's row stands.
                val winner = songDao.findBySourceVideoId(key) ?: throw t
                saved = winner.localUri == uri
                return Outcome.ALREADY
            }
            saved = true
            return Outcome.IMPORTED
        } finally {
            temp.delete()
            if (!saved) target.delete()
        }
    }

    private fun sha256Hex(file: File): String {
        val digest = MessageDigest.getInstance("SHA-256")
        file.inputStream().buffered().use { input ->
            val buffer = ByteArray(64 * 1024)
            while (true) {
                val read = input.read(buffer)
                if (read < 0) break
                digest.update(buffer, 0, read)
            }
        }
        return digest.digest().joinToString("") { "%02x".format(it) }
    }

    companion object {
        const val KEY_PREFIX = "local-"

        /** 6 + 26 = 32 characters, the longest id a sync blob name allows. */
        private const val HASH_CHARS = 26
    }
}
