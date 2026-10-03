package com.crazyman28.musicapp.data.settings

import java.io.File
import java.nio.file.Files
import java.util.concurrent.CountDownLatch
import java.util.concurrent.Executors
import java.util.concurrent.TimeUnit
import kotlin.test.AfterTest
import kotlin.test.Test
import kotlin.test.assertEquals
import kotlin.test.assertFalse
import kotlin.test.assertNull
import kotlin.test.assertTrue

class DesktopSecurePrefsTest {
    private val dir: File = Files.createTempDirectory("secure-prefs").toFile()

    @AfterTest
    fun cleanUp() {
        dir.deleteRecursively()
    }

    @Test
    fun valuesSurviveARestart_includingTheSyncCredentials() {
        DesktopSecurePrefs(dir).apply {
            mistralApiKey = "mistral-key"
            syncConnectionJson = """{"hubId":"h"}"""
            syncCursorJson = """{"seq":5}"""
        }
        val reopened = DesktopSecurePrefs(dir)
        assertEquals("mistral-key", reopened.mistralApiKey)
        assertEquals("""{"hubId":"h"}""", reopened.syncConnectionJson)
        assertEquals("""{"seq":5}""", reopened.syncCursorJson)

        reopened.syncConnectionJson = null
        assertNull(DesktopSecurePrefs(dir).syncConnectionJson, "disconnecting forgets the credentials")
    }

    @Test
    fun theFileIsEncrypted_andNothingIsLeftBehind() {
        DesktopSecurePrefs(dir).mistralApiKey = "super-secret-api-key"
        val bytes = File(dir, "secure_prefs.enc").readBytes()
        assertFalse(String(bytes, Charsets.ISO_8859_1).contains("super-secret-api-key"), "keys must not be stored in the clear")
        assertFalse(File(dir, "secure_prefs.enc.tmp").exists(), "the swap file must not outlive a save")
    }

    /** The UI saves API keys while sync saves its cursor from another thread: no write may be lost or corrupt the file. */
    @Test
    fun concurrentSavesFromSeveralThreadsLoseNothing() {
        val prefs = DesktopSecurePrefs(dir)
        val threads = 8
        val rounds = 25
        val pool = Executors.newFixedThreadPool(threads)
        val start = CountDownLatch(1)
        val done = CountDownLatch(threads)
        repeat(threads) { t ->
            pool.execute {
                start.await()
                repeat(rounds) { round ->
                    when (t % 4) {
                        0 -> prefs.syncCursorJson = """{"seq":${t * 1000 + round}}"""
                        1 -> prefs.mistralApiKey = "key-$t-$round"
                        2 -> prefs.youtubeApiKey = "yt-$t-$round"
                        else -> prefs.defaultPlaylistId = (t * 1000 + round).toLong()
                    }
                }
                done.countDown()
            }
        }
        start.countDown()
        assertTrue(done.await(60, TimeUnit.SECONDS), "the writers did not finish")
        pool.shutdown()

        // A fresh instance has to read a complete, decryptable file holding the last value of every field.
        val reopened = DesktopSecurePrefs(dir)
        assertTrue(reopened.syncCursorJson?.startsWith("""{"seq":""") == true, "cursor lost: ${reopened.syncCursorJson}")
        assertTrue(reopened.mistralApiKey?.startsWith("key-") == true, "Mistral key lost: ${reopened.mistralApiKey}")
        assertTrue(reopened.youtubeApiKey?.startsWith("yt-") == true, "YouTube key lost: ${reopened.youtubeApiKey}")
        assertTrue(reopened.defaultPlaylistId != null, "default playlist lost")
        assertFalse(File(dir, "secure_prefs.enc.tmp").exists())
    }
}
