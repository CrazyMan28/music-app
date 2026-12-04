package com.crazyman28.musicapp.sync

import com.crazyman28.musicapp.data.db.SyncBlobEntity
import com.crazyman28.musicapp.data.db.SyncDao
import com.crazyman28.musicapp.sync.protocol.BlobNames
import com.crazyman28.musicapp.sync.protocol.SongAudio
import java.io.File
import java.nio.file.Files
import java.nio.file.StandardCopyOption
import kotlinx.coroutines.Dispatchers
import kotlinx.coroutines.withContext

/**
 * Remembers each audio file's SHA-256 (keyed by size and modification time) and whether the hub is
 * known to have it, so a large file is hashed once and not re-checked on every sync.
 */
internal class BlobIndex(private val syncDao: SyncDao) {
    suspend fun sha256(videoId: String, ext: String, file: File): String {
        val bytes = file.length()
        val modified = file.lastModified()
        val cached = syncDao.blob(videoId)
        if (cached != null && cached.ext == ext && cached.bytes == bytes && cached.lastModified == modified) return cached.sha256
        val sha = withContext(Dispatchers.IO) { HubApi.sha256Of(file) }
        // New or changed content: whatever the hub has is no longer known to match.
        syncDao.upsertBlob(SyncBlobEntity(videoId, ext, bytes, modified, sha, onHub = false))
        return sha
    }

    suspend fun isOnHub(videoId: String): Boolean = syncDao.blob(videoId)?.onHub == true

    suspend fun markOnHub(videoId: String, onHub: Boolean) {
        val blob = syncDao.blob(videoId) ?: return
        if (blob.onHub != onHub) syncDao.upsertBlob(blob.copy(onHub = onHub))
    }
}

internal class BlobTransfer(
    private val index: BlobIndex,
    private val musicPaths: MusicLibraryPaths,
) {
    /**
     * Makes sure the hub has this audio file, uploading it if not. Returns true when an upload
     * happened. [force] skips the "known to be there" shortcut (the hub said it lost the file).
     */
    suspend fun ensureOnHub(api: HubApi, videoId: String, ext: String, file: File, force: Boolean = false): Boolean {
        val name = BlobNames.of(videoId, ext)
        val sha = index.sha256(videoId, ext, file)
        if (!force && index.isOnHub(videoId)) return false
        if (api.blobHash(name)?.equals(sha, ignoreCase = true) == true) {
            index.markOnHub(videoId, true)
            return false
        }
        api.uploadBlob(name, file, sha)
        index.markOnHub(videoId, true)
        return true
    }

    /**
     * Brings the hub's audio for [videoId] into the music folder and returns the file. A file that is
     * already there with the right hash is adopted without any download. Otherwise the audio is fetched
     * (resuming a partial download from an earlier attempt), verified against the hash in the song's
     * record, and moved into place atomically, so the music folder never holds half a file.
     */
    suspend fun fetch(api: HubApi, videoId: String, audio: SongAudio): File {
        val name = BlobNames.of(videoId, audio.ext)
        val directory = withContext(Dispatchers.IO) { musicPaths.musicDir().also { it.mkdirs() } }
        val target = File(directory, name)
        if (target.isFile && index.sha256(videoId, audio.ext, target).equals(audio.sha256, ignoreCase = true)) {
            index.markOnHub(videoId, true)
            return target
        }
        val part = File(directory, ".$name.sync-part")
        api.downloadBlob(name, part, audio.sha256)
        withContext(Dispatchers.IO) {
            Files.move(part.toPath(), target.toPath(), StandardCopyOption.REPLACE_EXISTING, StandardCopyOption.ATOMIC_MOVE)
        }
        index.sha256(videoId, audio.ext, target)
        index.markOnHub(videoId, true)
        return target
    }
}
