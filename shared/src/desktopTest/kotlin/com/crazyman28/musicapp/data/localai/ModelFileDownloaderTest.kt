package com.crazyman28.musicapp.data.localai

import com.sun.net.httpserver.HttpServer
import java.io.File
import java.net.InetSocketAddress
import java.nio.file.Files
import java.util.concurrent.CountDownLatch
import java.util.concurrent.CopyOnWriteArrayList
import java.util.concurrent.TimeUnit
import kotlin.test.AfterTest
import kotlin.test.Test
import kotlin.test.assertContentEquals
import kotlin.test.assertEquals
import kotlin.test.assertFailsWith
import kotlin.test.assertFalse
import kotlin.test.assertTrue
import kotlinx.coroutines.CancellationException
import kotlinx.coroutines.Dispatchers
import kotlinx.coroutines.async
import kotlinx.coroutines.runBlocking
import kotlinx.coroutines.withContext

class ModelFileDownloaderTest {
    private val body = ByteArray(3_000_000) { (it % 251).toByte() }
    private val dir: File = Files.createTempDirectory("model-dl").toFile()
    private val target = File(dir, "tiny.gguf")
    private val part = File(dir, "tiny.gguf.part")
    private val rangesSeen = CopyOnWriteArrayList<String?>()
    private var honorRange = true
    private var status = 200
    private var stall: CountDownLatch? = null

    private val server = HttpServer.create(InetSocketAddress("127.0.0.1", 0), 0).apply {
        createContext("/model.gguf") { ex ->
            val range = ex.requestHeaders.getFirst("Range")
            rangesSeen += range
            if (status != 200) {
                ex.sendResponseHeaders(status, -1); ex.close(); return@createContext
            }
            val start = range?.takeIf { honorRange }?.removePrefix("bytes=")?.removeSuffix("-")?.toInt() ?: 0
            if (start >= body.size) {
                ex.sendResponseHeaders(416, -1); ex.close(); return@createContext
            }
            ex.sendResponseHeaders(if (start > 0) 206 else 200, (body.size - start).toLong())
            ex.responseBody.use { out ->
                out.write(body, start, 1_000_000.coerceAtMost(body.size - start))
                stall?.await(10, TimeUnit.SECONDS)
                if (start + 1_000_000 < body.size) out.write(body, start + 1_000_000, body.size - start - 1_000_000)
            }
        }
        start()
    }
    private val url = "http://127.0.0.1:${server.address.port}/model.gguf"
    private val downloader = ModelFileDownloader()

    @AfterTest
    fun tearDown() {
        stall?.countDown()
        server.stop(0)
        dir.deleteRecursively()
    }

    @Test
    fun downloadsTheWholeFileAndReportsProgress() = runBlocking {
        val progress = mutableListOf<Pair<Long, Long>>()
        downloader.download(url, target, expectedBytes = body.size.toLong()) { bytes, total -> progress += bytes to total }
        assertContentEquals(body, target.readBytes())
        assertFalse(part.exists(), "the partial file is renamed into place")
        assertEquals(body.size.toLong() to body.size.toLong(), progress.last())
    }

    @Test
    fun resumesFromAPartialFileWithARangeRequest() = runBlocking {
        part.writeBytes(body.copyOf(1_234_567))
        downloader.download(url, target, expectedBytes = body.size.toLong())
        assertEquals("bytes=1234567-", rangesSeen.single())
        assertContentEquals(body, target.readBytes())
    }

    @Test
    fun startsOverWhenTheServerIgnoresTheRange() = runBlocking {
        honorRange = false
        part.writeBytes(ByteArray(500) { 9 })
        downloader.download(url, target, expectedBytes = body.size.toLong())
        assertContentEquals(body, target.readBytes())
    }

    @Test
    fun anAlreadyCompletePartialFileIsAccepted() = runBlocking {
        part.writeBytes(body)
        downloader.download(url, target, expectedBytes = body.size.toLong())
        assertContentEquals(body, target.readBytes())
    }

    @Test
    fun aMissingFileSaysSo() = runBlocking {
        status = 404
        val e = assertFailsWith<ModelDownloadException> { downloader.download(url, target, expectedBytes = 0) }
        assertEquals("Model file not found (HTTP 404).", e.message)
        assertFalse(e.retryable)
    }

    @Test
    fun aGatedModelAsksForABrowserDownload() = runBlocking {
        status = 401
        val e = assertFailsWith<ModelDownloadException> { downloader.download(url, target, expectedBytes = 0) }
        assertTrue("sign-in" in e.message.orEmpty(), e.message)
    }

    @Test
    fun aFileOfTheWrongSizeIsThrownAwayInsteadOfInstalled() = runBlocking {
        val e = assertFailsWith<ModelDownloadException> { downloader.download(url, target, expectedBytes = body.size + 10L) }
        assertTrue("incomplete" in e.message.orEmpty(), e.message)
        assertFalse(target.exists())
        assertFalse(part.exists(), "a wrong file must not be resumed")
    }

    @Test
    fun cancellingStopsTheTransferAndKeepsThePartForLater() = runBlocking {
        stall = CountDownLatch(1)
        val progressed = CountDownLatch(1)
        val job = async(Dispatchers.IO) {
            downloader.download(url, target, expectedBytes = body.size.toLong()) { _, _ -> progressed.countDown() }
        }
        withContext(Dispatchers.IO) { assertTrue(progressed.await(10, TimeUnit.SECONDS)) }
        job.cancel()
        assertFailsWith<CancellationException> { job.await() }
        assertFalse(target.exists())
        assertTrue(part.length() > 0, "kept for resuming")
    }

    @Test
    fun failuresAreDescribedInPlainWords() {
        assertEquals("Model file not found (HTTP 404).", ModelFileDownloader.describe(ModelDownloadException("Model file not found (HTTP 404).")))
        val offline = ModelFileDownloader.describe(java.net.UnknownHostException("huggingface.co"))
        assertTrue("internet" in offline && "huggingface.co" in offline, offline)
        val dropped = ModelFileDownloader.describe(java.io.IOException("Connection closed early (5 of 9 bytes)"))
        assertTrue("interrupted" in dropped && "Try again" in dropped, dropped)
    }
}
