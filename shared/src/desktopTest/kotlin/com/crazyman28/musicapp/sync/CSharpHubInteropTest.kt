package com.crazyman28.musicapp.sync

import com.crazyman28.musicapp.sync.protocol.PairingLink
import java.io.File
import kotlin.test.Test
import kotlin.test.assertContentEquals
import kotlin.test.assertEquals
import kotlin.test.assertIs
import kotlin.test.assertTrue
import kotlinx.coroutines.runBlocking

/**
 * The phone's sync engine (this module's SyncEngine, the code Android runs) against the C# hub of the
 * native PC apps. Driven by the C# test KotlinInteropTests.The_kotlin_engine_syncs_through_the_csharp_hub,
 * which starts the hub, writes two pairing links and a song's audio into MUSICAPP_CSHARP_HUB_DIR, runs this
 * test, then checks what arrived on the C# side. Skipped without that variable.
 */
class CSharpHubInteropTest {
    @Test
    fun theKotlinEngineSyncsThroughTheCSharpHub() = runBlocking {
        val dir = System.getenv("MUSICAPP_CSHARP_HUB_DIR")
        if (dir.isNullOrBlank()) {
            println("Skipped: run through the C# interop test (MUSICAPP_SYNC_INTEROP=1).")
            return@runBlocking
        }
        val clock = TestClock(System.currentTimeMillis())
        val a = TestDevice("Kotlin A", clock)
        val b = TestDevice("Kotlin B", clock)
        try {
            val csharpAudio = File(dir, "csharp-song.m4a").readBytes()
            assertIs<PairResult.Success>(a.pairWith(PairingLink.parse(File(dir, "link-a.txt").readText().trim())))

            // A song the C# device synced arrives with its audio (GET of the blob).
            val first = a.syncOk()
            assertEquals(1, first.audioDownloaded)
            assertEquals("From C#", a.songTitles()["cShArPsOnG1"])
            assertContentEquals(csharpAudio, File(a.musicDir, "cShArPsOnG1.m4a").readBytes())

            // A's own song goes up (PUT), in a playlist with the C# song.
            clock.advance(5_000)
            a.addSong("kOtLiNsOnG1", "From Kotlin")
            a.createPlaylist("Kotlin mix")
            a.addToPlaylist("Kotlin mix", "kOtLiNsOnG1")
            a.addToPlaylist("Kotlin mix", "cShArPsOnG1")
            assertEquals(1, a.syncOk().audioUploaded)

            // B resumes a download cut off earlier (Range), and has the Kotlin song's file already: the hub's
            // hash (HEAD) shows it holds the same audio, so nothing is uploaded again.
            File(b.musicDir, ".cShArPsOnG1.m4a.sync-part").writeBytes(csharpAudio.copyOfRange(0, 7_000))
            clock.advance(5_000)
            b.addSong("kOtLiNsOnG1", "From Kotlin, seen on B")
            assertIs<PairResult.Success>(b.pairWith(PairingLink.parse(File(dir, "link-b.txt").readText().trim())))
            val second = b.syncOk()
            assertEquals(1, second.audioDownloaded)
            assertEquals(0, second.audioUploaded)
            assertContentEquals(csharpAudio, File(b.musicDir, "cShArPsOnG1.m4a").readBytes())
            assertEquals(listOf("kOtLiNsOnG1", "cShArPsOnG1"), b.playlistSongs("Kotlin mix"))
            assertTrue(b.songTitles().keys.containsAll(listOf("kOtLiNsOnG1", "cShArPsOnG1")))

            // Everything is in step: another pass on each moves nothing.
            assertEquals(0, a.syncOk().recordsPushed)
            assertEquals(0, b.syncOk().recordsPushed)
        } finally {
            a.close()
            b.close()
        }
    }
}
