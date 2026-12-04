package com.crazyman28.musicapp.relay

import com.crazyman28.musicapp.sync.protocol.BlobNames
import com.crazyman28.musicapp.sync.protocol.OwnerOnlyFiles
import com.crazyman28.musicapp.sync.protocol.Protocol
import java.io.Closeable
import java.io.File
import java.io.FileOutputStream
import java.io.InputStream
import java.nio.file.Files
import java.nio.file.StandardCopyOption
import java.security.MessageDigest
import java.util.UUID

/** How an upload ended. */
sealed interface PutResult {
    data object Stored : PutResult

    /** The bytes received do not hash to what the client promised: corrupt or tampered. Nothing was stored. */
    data object HashMismatch : PutResult

    /** More bytes than the client announced, or than the hub allows. Nothing was stored. */
    data object TooLarge : PutResult

    /** Fewer bytes than the client announced (a cut-off upload). Nothing was stored. */
    data object Incomplete : PutResult
}

/**
 * Audio files, stored as `<videoId>.<ext>` in one directory. On a PC that hosts sync this is the
 * app's own music folder, whose files use the same names, so the audio exists once, not twice.
 *
 * Names arrive off the network, so [fileFor] only ever returns a plain file inside [directory]
 * (see [BlobNames]); an upload becomes visible only once it is complete and verified, by an atomic
 * rename from a hidden temp file.
 */
class BlobStore(
    val directory: File,
    private val store: HubStore,
    private val maxBytes: Long = Protocol.MAX_BLOB_BYTES,
) {
    init {
        // A new blob folder is private to the user running the relay; an existing one (the desktop app's music folder) is left alone.
        OwnerOnlyFiles.createDirectory(directory)
        // An upload that died mid-way leaves a temp file behind; sweep the stale ones.
        val cutoff = System.currentTimeMillis() - STALE_PART_MS
        directory.listFiles { f -> f.name.startsWith(".") && f.name.contains(PART_MARKER) && f.lastModified() < cutoff }
            ?.forEach { it.delete() }
    }

    /** The file for a valid blob name, or null for any name that is not a plain `<videoId>.<ext>`. */
    fun fileFor(name: String): File? = BlobNames.parse(name)?.let { File(directory, name) }

    fun exists(name: String): Boolean = fileFor(name)?.isFile == true

    fun size(name: String): Long? = fileFor(name)?.takeIf { it.isFile }?.length()

    /**
     * The SHA-256 of a stored file (lower-case hex), or null when there is no such file. Hashing is
     * cached by (size, modification time), so a file the hub did not write itself, such as one the
     * host app downloaded, is hashed once.
     */
    fun sha256(name: String): String? {
        val file = fileFor(name)?.takeIf { it.isFile } ?: return null
        val bytes = file.length()
        val mtime = file.lastModified()
        store.cachedBlobHash(name, bytes, mtime)?.let { return it }
        val digest = MessageDigest.getInstance("SHA-256")
        file.inputStream().use { input ->
            val buffer = ByteArray(BUFFER)
            while (true) {
                val read = input.read(buffer)
                if (read < 0) break
                digest.update(buffer, 0, read)
            }
        }
        return digest.digest().toHex().also { store.cacheBlobHash(name, bytes, mtime, it) }
    }

    fun delete(name: String): Boolean {
        val file = fileFor(name) ?: return false
        store.forgetBlobHash(name)
        return file.delete()
    }

    /**
     * Starts an upload of [name]. Feed it with [Upload.write], then [Upload.commit]; always [Upload.close]
     * it (committing makes close a no-op). Returns null for an invalid name.
     */
    fun beginUpload(name: String): Upload? {
        val target = fileFor(name) ?: return null
        return Upload(name, target, File(directory, ".$name$PART_MARKER${UUID.randomUUID()}"))
    }

    /** Convenience for tests and tools: a whole upload from a stream. */
    fun put(name: String, expectedSha256: String, declaredBytes: Long, input: InputStream): PutResult {
        val upload = beginUpload(name) ?: throw IllegalArgumentException("Invalid blob name")
        upload.use {
            val buffer = ByteArray(BUFFER)
            while (true) {
                val read = input.read(buffer)
                if (read < 0) break
                if (!upload.write(buffer, 0, read)) return PutResult.TooLarge
            }
            return upload.commit(expectedSha256, declaredBytes)
        }
    }

    inner class Upload internal constructor(
        private val name: String,
        private val target: File,
        private val part: File,
    ) : Closeable {
        private val digest = MessageDigest.getInstance("SHA-256")
        private val out = FileOutputStream(part)
        private var received = 0L
        private var finished = false

        /** False once the upload exceeds what the hub allows; the caller should stop and answer 413. */
        fun write(buffer: ByteArray, offset: Int, length: Int): Boolean {
            received += length
            if (received > maxBytes) return false
            digest.update(buffer, offset, length)
            out.write(buffer, offset, length)
            return true
        }

        fun commit(expectedSha256: String, declaredBytes: Long): PutResult {
            check(!finished) { "Upload already finished" }
            finished = true
            out.flush()
            out.fd.sync()
            out.close()
            val result = when {
                received > declaredBytes -> PutResult.TooLarge
                received < declaredBytes -> PutResult.Incomplete
                !digest.digest().toHex().equals(expectedSha256, ignoreCase = true) -> PutResult.HashMismatch
                else -> PutResult.Stored
            }
            if (result == PutResult.Stored) {
                Files.move(part.toPath(), target.toPath(), StandardCopyOption.REPLACE_EXISTING, StandardCopyOption.ATOMIC_MOVE)
                store.forgetBlobHash(name) // the cached hash described the file that was just replaced
            } else {
                part.delete()
            }
            return result
        }

        override fun close() {
            if (!finished) {
                finished = true
                runCatching { out.close() }
                part.delete()
            }
        }
    }

    private companion object {
        const val BUFFER = 64 * 1024
        const val PART_MARKER = ".part-"
        const val STALE_PART_MS = 24L * 60 * 60 * 1000

        fun ByteArray.toHex(): String = joinToString("") { "%02x".format(it) }
    }
}
