package com.crazyman28.musicapp.relay

import java.io.ByteArrayInputStream
import java.io.File
import java.nio.file.Files
import java.security.MessageDigest
import kotlin.test.Test
import kotlin.test.assertContentEquals
import kotlin.test.assertEquals
import kotlin.test.assertFalse
import kotlin.test.assertNotNull
import kotlin.test.assertNull
import kotlin.test.assertTrue

internal fun sha256(bytes: ByteArray): String =
    MessageDigest.getInstance("SHA-256").digest(bytes).joinToString("") { "%02x".format(it) }

internal class BlobFixture(maxBytes: Long = 10_000_000L) : AutoCloseable {
    val directory = Files.createTempDirectory("blob-store").toFile()
    val store = HubStore(File(directory, "hub.db"))
    val blobs = BlobStore(File(directory, "blobs"), store, maxBytes)

    fun put(name: String, bytes: ByteArray, sha: String = sha256(bytes), declared: Long = bytes.size.toLong()) =
        blobs.put(name, sha, declared, ByteArrayInputStream(bytes))

    override fun close() {
        store.close()
        directory.deleteRecursively()
    }
}

internal inline fun withBlobs(maxBytes: Long = 10_000_000L, block: (BlobFixture) -> Unit) {
    BlobFixture(maxBytes).use(block)
}

class BlobStoreTest {
    private val name = "dQw4w9WgXcQ.m4a"

    @Test
    fun `a verified upload becomes visible with its hash`() = withBlobs { f ->
        val bytes = ByteArray(200_000) { (it % 251).toByte() }

        assertEquals(PutResult.Stored, f.put(name, bytes))

        assertContentEquals(bytes, f.blobs.fileFor(name)!!.readBytes())
        assertEquals(sha256(bytes), f.blobs.sha256(name))
        assertEquals(bytes.size.toLong(), f.blobs.size(name))
        assertTrue(f.blobs.exists(name))
    }

    @Test
    fun `corrupt data is rejected and leaves nothing behind`() = withBlobs { f ->
        val bytes = "real audio".toByteArray()

        val result = f.put(name, bytes, sha = sha256("something else".toByteArray()))

        assertEquals(PutResult.HashMismatch, result)
        assertFalse(f.blobs.exists(name))
        assertEquals(emptyList(), f.blobs.directory.list()!!.toList(), "no temp file may be left behind")
    }

    @Test
    fun `the expected hash may be written in upper case`() = withBlobs { f ->
        val bytes = "audio".toByteArray()

        assertEquals(PutResult.Stored, f.put(name, bytes, sha = sha256(bytes).uppercase()))
    }

    @Test
    fun `a cut off upload is not stored`() = withBlobs { f ->
        val bytes = ByteArray(1000) { 1 }

        assertEquals(PutResult.Incomplete, f.put(name, bytes, declared = 2000))
        assertFalse(f.blobs.exists(name))
    }

    @Test
    fun `more data than announced is not stored`() = withBlobs { f ->
        val bytes = ByteArray(1000) { 1 }

        assertEquals(PutResult.TooLarge, f.put(name, bytes, declared = 500))
        assertFalse(f.blobs.exists(name))
    }

    @Test
    fun `the size cap stops an upload as soon as it is exceeded`() = withBlobs(maxBytes = 1_000) { f ->
        val bytes = ByteArray(5_000) { 1 }

        assertEquals(PutResult.TooLarge, f.put(name, bytes))
        assertFalse(f.blobs.exists(name))
        assertEquals(emptyList(), f.blobs.directory.list()!!.toList())
    }

    @Test
    fun `an upload that is abandoned cleans up its temp file`() = withBlobs { f ->
        val upload = f.blobs.beginUpload(name)!!
        upload.write(ByteArray(100), 0, 100)
        assertTrue(f.blobs.directory.list()!!.any { it.contains(".part-") }, "the data is in a hidden temp file meanwhile")

        upload.close()

        assertEquals(emptyList(), f.blobs.directory.list()!!.toList())
        assertFalse(f.blobs.exists(name))
    }

    @Test
    fun `half an upload is never visible under the real name`() = withBlobs { f ->
        val upload = f.blobs.beginUpload(name)!!
        upload.write(ByteArray(100), 0, 100)

        assertNull(f.blobs.size(name))
        assertNull(f.blobs.sha256(name))
        upload.close()
    }

    @Test
    fun `uploading again replaces the file and refreshes the hash`() = withBlobs { f ->
        f.put(name, "first".toByteArray())
        assertEquals(sha256("first".toByteArray()), f.blobs.sha256(name))

        f.put(name, "second version".toByteArray())

        assertEquals(sha256("second version".toByteArray()), f.blobs.sha256(name))
        assertEquals("second version", f.blobs.fileFor(name)!!.readText())
    }

    @Test
    fun `a failed re-upload keeps the good file that was already there`() = withBlobs { f ->
        f.put(name, "good".toByteArray())

        assertEquals(PutResult.HashMismatch, f.put(name, "bad".toByteArray(), sha = sha256("other".toByteArray())))

        assertEquals("good", f.blobs.fileFor(name)!!.readText())
    }

    @Test
    fun `a file the hub did not write itself is hashed once and then cached`() = withBlobs { f ->
        // On a PC host the app's own downloader puts files in this directory.
        val bytes = "downloaded by the app".toByteArray()
        File(f.blobs.directory, name).writeBytes(bytes)

        assertEquals(sha256(bytes), f.blobs.sha256(name))
        val file = f.blobs.fileFor(name)!!
        assertEquals(sha256(bytes), f.store.cachedBlobHash(name, file.length(), file.lastModified()))
    }

    @Test
    fun `the cached hash is dropped when the file changes under it`() = withBlobs { f ->
        File(f.blobs.directory, name).writeBytes("v1".toByteArray())
        f.blobs.sha256(name)

        val file = File(f.blobs.directory, name)
        file.writeBytes("a different, longer v2".toByteArray())
        file.setLastModified(file.lastModified() + 5_000)

        assertEquals(sha256("a different, longer v2".toByteArray()), f.blobs.sha256(name))
    }

    @Test
    fun `deleting removes the file and its hash`() = withBlobs { f ->
        f.put(name, "x".toByteArray())

        assertTrue(f.blobs.delete(name))

        assertFalse(f.blobs.exists(name))
        assertNull(f.blobs.sha256(name))
        assertFalse(f.blobs.delete(name), "already gone")
    }

    @Test
    fun `hostile names never reach the file system`() = withBlobs { f ->
        File(f.directory, "secret.m4a").writeText("not for you")

        listOf(
            "../secret.m4a",
            "..%2Fsecret.m4a",
            "../../etc/passwd",
            "/etc/passwd",
            "a/b.m4a",
            "..\\secret.m4a",
            ".hidden.m4a",
            "dQw4w9WgXcQ.m4a/../../secret.m4a",
            "dQw4w9WgXcQ.m4a\u0000.txt",
            "dQw4w9WgXcQ",
            "",
            "hub.db",
        ).forEach { hostile ->
            assertNull(f.blobs.fileFor(hostile), "'$hostile' must be refused")
            assertNull(f.blobs.beginUpload(hostile), "'$hostile' must not be uploadable")
            assertNull(f.blobs.sha256(hostile))
            assertFalse(f.blobs.delete(hostile))
        }
        assertEquals("not for you", File(f.directory, "secret.m4a").readText(), "files outside the blob directory are untouched")
    }

    @Test
    fun `stale temp files from a crashed upload are swept at start up`() {
        val dir = Files.createTempDirectory("blob-sweep").toFile()
        try {
            val blobDir = File(dir, "blobs").apply { mkdirs() }
            val stale = File(blobDir, ".dQw4w9WgXcQ.m4a.part-old").apply { writeText("x"); setLastModified(System.currentTimeMillis() - 2 * 24 * 3600 * 1000L) }
            val fresh = File(blobDir, ".dQw4w9WgXcQ.m4a.part-new").apply { writeText("x") }
            val real = File(blobDir, "dQw4w9WgXcQ.m4a").apply { writeText("audio"); setLastModified(System.currentTimeMillis() - 5 * 24 * 3600 * 1000L) }
            val store = HubStore(File(dir, "hub.db"))

            BlobStore(blobDir, store)

            assertFalse(stale.exists(), "an old temp file is removed")
            assertTrue(fresh.exists(), "an upload that may still be running is left alone")
            assertNotNull(real.takeIf { it.exists() }, "real audio is never touched, however old")
            store.close()
        } finally {
            dir.deleteRecursively()
        }
    }
}
