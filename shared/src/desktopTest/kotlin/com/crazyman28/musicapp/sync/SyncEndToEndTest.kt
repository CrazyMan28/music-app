package com.crazyman28.musicapp.sync

import com.crazyman28.musicapp.data.db.ChatMessageEntity
import com.crazyman28.musicapp.data.db.ChatSessionEntity
import com.crazyman28.musicapp.data.settings.LibrarySort
import com.crazyman28.musicapp.sync.protocol.HubIdentity
import com.crazyman28.musicapp.sync.protocol.RecordTypes
import com.crazyman28.musicapp.sync.protocol.SyncRecord
import java.io.File
import kotlin.test.Test
import kotlin.test.assertContentEquals
import kotlin.test.assertEquals
import kotlin.test.assertFalse
import kotlin.test.assertIs
import kotlin.test.assertNotNull
import kotlin.test.assertNull
import kotlin.test.assertTrue
import kotlinx.coroutines.runBlocking
import kotlinx.serialization.json.buildJsonObject
import kotlinx.serialization.json.put

/** Pairing, and what happens when the hub is unreachable, unknown or no longer trusts the device. */
class SyncPairingTest {
    @Test
    fun `pairing connects the device and a first sync of an empty library succeeds`() = withSync { hub, (a), _ ->
        val connection = a.pairOk(hub)

        assertEquals("Test hub", connection.name)
        assertEquals(connection, a.engine.connection())
        assertIs<SyncOutcome.Success>(a.sync())
    }

    @Test
    fun `a pairing code works once`() = withSync { hub, (a, b), _ ->
        val link = hub.link()

        assertIs<PairResult.Success>(a.pairWith(link))
        val second = assertIs<PairResult.Failure>(b.pairWith(link))

        assertTrue("already been used" in second.message, second.message)
        assertNull(b.engine.connection())
    }

    @Test
    fun `a hub whose certificate does not match the code is refused`() = withSync { hub, (a), _ ->
        val real = hub.link()
        val impostor = real.copy(fingerprint = HubIdentity.generate().fingerprint)

        val result = assertIs<PairResult.Failure>(a.pairWith(impostor))

        assertTrue("Couldn't reach" in result.message, result.message)
        assertNull(a.engine.connection())
        assertEquals(0, hub.host.devices().size, "the hub must not have been asked to pair anything")
    }

    @Test
    fun `an unreachable hub is reported without saving anything`() = withSync { hub, (a), _ ->
        val link = hub.link().let { it.copy(addresses = listOf(com.crazyman28.musicapp.sync.protocol.HubAddress("127.0.0.1", 1))) }

        val result = assertIs<PairResult.Failure>(a.pairWith(link))

        assertTrue("Couldn't reach" in result.message)
        assertNull(a.engine.connection())
    }

    @Test
    fun `an engine that was never paired does nothing`() = withSync { _, (a), _ ->
        assertEquals(SyncOutcome.NotConnected, a.sync())
    }

    @Test
    fun `disconnecting keeps the library and removes the device from the hub`() = withSync { hub, (a), _ ->
        a.pairOk(hub)
        a.addSong("aaaaaaaaaaa")
        a.syncOk()

        a.engine.disconnect()

        assertNull(a.engine.connection())
        assertNull(a.credentials.cursorJson)
        assertEquals(setOf("aaaaaaaaaaa"), a.songTitles().keys, "the library must be left exactly as it was")
        assertTrue(hub.host.devices().single().isRevoked)
        assertEquals(SyncOutcome.NotConnected, a.sync())
    }

    @Test
    fun `a device that was removed from the hub learns about it`() = withSync { hub, (a), _ ->
        a.pairOk(hub)
        a.syncOk()

        hub.host.revoke(hub.host.devices().single().id)

        assertEquals(SyncOutcome.Revoked, a.sync())
    }

    @Test
    fun `an unreachable hub is offline, and syncing recovers when it comes back`() = withSync { hub, (a), _ ->
        a.pairOk(hub)
        a.addSong("aaaaaaaaaaa")
        a.syncOk()

        hub.stop()
        a.addSong("bbbbbbbbbbb")
        assertIs<SyncOutcome.Offline>(a.sync())

        hub.restart()
        a.syncOk()
        assertTrue(hub.host.store.record(RecordTypes.SONG, "bbbbbbbbbbb") != null, "the change made while offline arrives once the hub is back")
    }
}

/** The library itself: songs and their audio, playlists, liked songs, labels, deletes. */
class SyncLibraryTest {
    @Test
    fun `a song and its audio reach another device`() = withSync { hub, (a, b), _ ->
        a.pairOk(hub)
        b.pairOk(hub)
        a.addSong("aaaaaaaaaaa", title = "First song")
        a.syncOk()

        val summary = b.syncOk()

        assertEquals(mapOf("aaaaaaaaaaa" to "First song"), b.songTitles())
        assertContentEquals(a.audioBytes("aaaaaaaaaaa"), b.fileBytes("aaaaaaaaaaa"), "the audio must arrive byte for byte")
        assertEquals(1, summary.audioDownloaded)
        assertTrue(File(b.musicDir, "aaaaaaaaaaa.m4a").isFile, "stored where the app keeps its downloads")
        assertTrue(hub.host.blobs.exists("aaaaaaaaaaa.m4a"), "the hub keeps a copy for devices that join later")
    }

    @Test
    fun `a device that joins later gets everything that was synced before`() = withSync(listOf("A", "B", "C")) { hub, (a, b, c), _ ->
        a.pairOk(hub)
        a.addSong("aaaaaaaaaaa")
        a.addSong("bbbbbbbbbbb")
        a.createPlaylist("Mix")
        a.addToPlaylist("Mix", "aaaaaaaaaaa")
        a.addToPlaylist("Mix", "bbbbbbbbbbb")
        a.like("bbbbbbbbbbb")
        a.syncOk()

        b.pairOk(hub)
        c.pairOk(hub)
        b.syncOk()
        c.syncOk()

        for (device in listOf(b, c)) {
            assertEquals(setOf("aaaaaaaaaaa", "bbbbbbbbbbb"), device.songTitles().keys, device.name)
            assertEquals(listOf("aaaaaaaaaaa", "bbbbbbbbbbb"), device.playlistSongs("Mix"), device.name)
            assertEquals(listOf("bbbbbbbbbbb"), device.likedSongs(), device.name)
        }
    }

    @Test
    fun `playlists keep their order, follow renames and removals`() = withSync { hub, (a, b), _ ->
        a.pairOk(hub)
        b.pairOk(hub)
        listOf("aaaaaaaaaaa", "bbbbbbbbbbb", "ccccccccccc").forEach { a.addSong(it) }
        a.createPlaylist("Road trip")
        listOf("ccccccccccc", "aaaaaaaaaaa", "bbbbbbbbbbb").forEach { a.addToPlaylist("Road trip", it) }
        a.syncOk()
        b.syncOk()
        assertEquals(listOf("ccccccccccc", "aaaaaaaaaaa", "bbbbbbbbbbb"), b.playlistSongs("Road trip"))

        a.playlists.renamePlaylist(a.playlistId("Road trip"), "Summer")
        a.playlists.removeSongFromPlaylist(a.playlistId("Summer"), a.songId("aaaaaaaaaaa"))
        a.syncOk()
        b.syncOk()

        assertEquals(listOf("Summer"), b.playlistNames())
        assertEquals(listOf("ccccccccccc", "bbbbbbbbbbb"), b.playlistSongs("Summer"))
    }

    @Test
    fun `liked songs sync both ways even though each device has its own liked playlist`() = withSync { hub, (a, b), _ ->
        a.pairOk(hub)
        b.pairOk(hub)
        a.addSong("aaaaaaaaaaa")
        a.addSong("bbbbbbbbbbb")
        a.like("aaaaaaaaaaa")
        a.syncOk()
        b.syncOk()
        assertEquals(listOf("aaaaaaaaaaa"), b.likedSongs())

        b.like("bbbbbbbbbbb") // likes another
        b.like("aaaaaaaaaaa") // and un-likes the first
        b.syncOk()
        a.syncOk()

        assertEquals(listOf("bbbbbbbbbbb"), a.likedSongs())
        assertEquals(listOf("bbbbbbbbbbb"), b.likedSongs())
        assertEquals(1, a.playlistNames().count { it == "Liked Songs" }, "liked songs must stay one playlist, not become two")
    }

    @Test
    fun `labels sync with the songs they are on`() = withSync { hub, (a, b), _ ->
        a.pairOk(hub)
        b.pairOk(hub)
        a.addSong("aaaaaaaaaaa")
        a.addLabel("Gym", "aaaaaaaaaaa")
        a.addLabel("Chill", "aaaaaaaaaaa")
        a.syncOk()

        b.syncOk()

        assertSameElements(listOf("Gym", "Chill"), b.labelsOf("aaaaaaaaaaa"))
    }

    @Test
    fun `deleting a song removes it, its file and the hub's copy everywhere`() = withSync(listOf("A", "B", "C")) { hub, (a, b, c), _ ->
        listOf(a, b, c).forEach { it.pairOk(hub) }
        a.addSong("aaaaaaaaaaa")
        a.createPlaylist("Mix")
        a.addToPlaylist("Mix", "aaaaaaaaaaa")
        a.syncOk()
        b.syncOk()
        c.syncOk()
        assertTrue(File(c.musicDir, "aaaaaaaaaaa.m4a").isFile)

        c.deleteSong("aaaaaaaaaaa")
        c.syncOk()
        a.syncOk()
        b.syncOk()

        for (device in listOf(a, b, c)) {
            assertTrue(device.songTitles().isEmpty(), "${device.name} still has the song")
            assertFalse(File(device.musicDir, "aaaaaaaaaaa.m4a").exists(), "${device.name} still has the file")
            assertEquals(emptyList(), device.playlistSongs("Mix"), device.name)
        }
        assertFalse(hub.host.blobs.exists("aaaaaaaaaaa.m4a"), "the hub must not keep audio nobody has any more")
    }

    @Test
    fun `a song re-added after being deleted comes back everywhere`() = withSync { hub, (a, b), _ ->
        a.pairOk(hub)
        b.pairOk(hub)
        a.addSong("aaaaaaaaaaa")
        a.syncOk()
        b.syncOk()
        a.deleteSong("aaaaaaaaaaa")
        a.syncOk()
        b.syncOk()
        assertTrue(b.songTitles().isEmpty())

        a.addSong("aaaaaaaaaaa", title = "Back again")
        a.syncOk()
        b.syncOk()

        assertEquals(mapOf("aaaaaaaaaaa" to "Back again"), b.songTitles())
        assertNotNull(b.fileBytes("aaaaaaaaaaa"))
    }

    @Test
    fun `a song whose file went missing is not treated as deleted, and is repaired later`() = withSync { hub, (a, b), _ ->
        a.pairOk(hub)
        b.pairOk(hub)
        a.addSong("aaaaaaaaaaa", title = "Original")
        a.syncOk()
        b.syncOk()

        File(b.musicDir, "aaaaaaaaaaa.m4a").delete() // the file vanishes (storage cleaned, SD card removed...)
        b.syncOk()
        assertNotNull(hub.host.store.record(RecordTypes.SONG, "aaaaaaaaaaa")?.takeIf { !it.deleted }, "a missing file must not delete the song for everyone")
        assertEquals(setOf("aaaaaaaaaaa"), a.songTitles().keys)

        // When another device later changes the song, this device fetches the audio again.
        a.db.syncDao().updateSongMetadata(a.songId("aaaaaaaaaaa"), "Renamed", "Artist", 0, null)
        a.syncOk()
        b.syncOk()

        assertEquals("Renamed", b.songTitles()["aaaaaaaaaaa"])
        assertContentEquals(a.audioBytes("aaaaaaaaaaa"), b.fileBytes("aaaaaaaaaaa"))
    }
}

/** Two devices disagreeing, and devices that already had a library when they first met. */
class SyncConflictTest {
    @Test
    fun `an edit made on this device before syncing is not overwritten by an older edit elsewhere`() = withSync { hub, (a, b), clock ->
        a.pairOk(hub)
        b.pairOk(hub)
        a.createPlaylist("Mix")
        a.syncOk()
        b.syncOk()

        a.playlists.renamePlaylist(a.playlistId("Mix"), "A's name")
        a.syncOk() // the hub now has A's edit
        clock.advance(60_000)
        b.playlists.renamePlaylist(b.playlistId("Mix"), "B's name") // made later, but B has not synced yet
        b.syncOk()
        a.syncOk()

        assertEquals(listOf("B's name"), b.playlistNames(), "B's own later edit must survive its next sync")
        assertEquals(listOf("B's name"), a.playlistNames())
    }

    @Test
    fun `the later edit wins when both devices edit while apart`() = withSync { hub, (a, b), clock ->
        a.pairOk(hub)
        b.pairOk(hub)
        a.createPlaylist("Mix")
        a.syncOk()
        b.syncOk()

        a.playlists.renamePlaylist(a.playlistId("Mix"), "First")
        a.syncOk()
        clock.advance(10_000)
        b.playlists.renamePlaylist(b.playlistId("Mix"), "Second")
        b.syncOk()
        a.syncOk()
        b.syncOk()

        assertEquals(listOf("Second"), a.playlistNames())
        assertEquals(listOf("Second"), b.playlistNames())
    }

    @Test
    fun `a push that loses to a newer edit takes the winner and counts the conflict`() = withSync { hub, (a, b), clock ->
        a.pairOk(hub)
        b.pairOk(hub)
        a.createPlaylist("Mix")
        a.syncOk()
        b.syncOk()

        b.playlists.renamePlaylist(b.playlistId("Mix"), "B's edit") // B will stamp this when its pass starts
        // Between B pulling and B pushing, A makes and publishes a newer edit of the same playlist.
        b.engine.beforePush = {
            clock.advance(60_000)
            a.playlists.renamePlaylist(a.playlistId("Mix"), "A's newer edit")
            assertIs<SyncOutcome.Success>(a.engine.runOnce())
        }

        val summary = b.syncOk()

        assertEquals(1, summary.conflictsLost)
        assertEquals(listOf("A's newer edit"), b.playlistNames(), "the loser adopts the winner immediately")
        assertEquals(listOf("A's newer edit"), a.playlistNames())
    }

    @Test
    fun `a delete beats an older edit but not a newer one`() = withSync { hub, (a, b), clock ->
        a.pairOk(hub)
        b.pairOk(hub)
        a.addSong("aaaaaaaaaaa", title = "Old title")
        a.syncOk()
        b.syncOk()

        b.deleteSong("aaaaaaaaaaa")
        b.syncOk()
        clock.advance(10_000)
        a.db.syncDao().updateSongMetadata(a.songId("aaaaaaaaaaa"), "Edited after the delete", "Artist", 0, null)
        a.syncOk() // newer than the delete: the song comes back
        b.syncOk()

        assertEquals("Edited after the delete", a.songTitles()["aaaaaaaaaaa"])
        assertEquals("Edited after the delete", b.songTitles()["aaaaaaaaaaa"])
    }

    @Test
    fun `playlists with the same name on two devices merge instead of duplicating`() = withSync { hub, (a, b), _ ->
        a.addSong("aaaaaaaaaaa")
        a.addSong("bbbbbbbbbbb")
        a.createPlaylist("Road trip")
        a.addToPlaylist("Road trip", "aaaaaaaaaaa")
        b.addSong("aaaaaaaaaaa") // the same song, downloaded separately
        b.addSong("ccccccccccc")
        b.createPlaylist("Road trip")
        b.addToPlaylist("Road trip", "ccccccccccc")

        a.pairOk(hub)
        b.pairOk(hub)
        a.syncOk()
        b.syncOk()
        a.syncOk()

        for (device in listOf(a, b)) {
            assertEquals(listOf("Road trip"), device.playlistNames(), "${device.name} must have one playlist, not two")
            assertSameElements(listOf("aaaaaaaaaaa", "ccccccccccc"), device.playlistSongs("Road trip"), device.name)
        }
    }

    @Test
    fun `a song both devices already have is not duplicated or downloaded again`() = withSync { hub, (a, b), _ ->
        a.addSong("aaaaaaaaaaa")
        b.addSong("aaaaaaaaaaa") // downloaded separately from the same video
        a.pairOk(hub)
        b.pairOk(hub)
        a.syncOk()

        val summary = b.syncOk()

        assertEquals(1, b.db.songDao().getAllOnce().size)
        assertEquals(0, summary.audioDownloaded, "the device already has the audio, so nothing is downloaded")
        assertEquals(1, hub.host.blobs.directory.listFiles { f -> f.name.endsWith(".m4a") }!!.size)
    }

    @Test
    fun `an unusable record is ignored and never mistaken for something deleted here`() = withSync { hub, (a, b), _ ->
        a.pairOk(hub)
        b.pairOk(hub)
        // A song record with no audio information: this version cannot make a song from it.
        val rogue = a.engine.connection()!!
        com.crazyman28.musicapp.sync.HubApi(
            baseUrl = "https://127.0.0.1:${hub.port}",
            fingerprint = rogue.fingerprint,
            deviceToken = rogue.deviceToken,
        ).push(listOf(SyncRecord(RecordTypes.SONG, "zzzzzzzzzzz", 1, "x", fields = buildJsonObject { put("title", "no audio") })))

        b.syncOk()
        b.syncOk()

        assertTrue(b.songTitles().isEmpty())
        val stored = hub.host.store.record(RecordTypes.SONG, "zzzzzzzzzzz")
        assertNotNull(stored)
        assertFalse(stored.deleted, "ignoring a record must not turn into a delete that is sent back to the hub")
    }
}

/** Behaviour over time: settling down, restrictions, interruptions and restores. */
class SyncDurabilityTest {
    @Test
    fun `syncing settles, so further rounds send and receive nothing new`() = withSync(listOf("A", "B", "C")) { hub, (a, b, c), _ ->
        listOf(a, b, c).forEach { it.pairOk(hub) }
        a.addSong("aaaaaaaaaaa")
        a.addSong("bbbbbbbbbbb")
        a.createPlaylist("Mix")
        a.addToPlaylist("Mix", "aaaaaaaaaaa")
        a.like("bbbbbbbbbbb")
        a.addLabel("Gym", "aaaaaaaaaaa")
        b.addSong("ccccccccccc")
        b.createPlaylist("Other")
        b.addToPlaylist("Other", "ccccccccccc")
        b.prefs.setAccent("Aqua")
        b.prefs.setLibrarySort(LibrarySort.TITLE)

        repeat(3) { listOf(a, b, c).forEach { it.syncOk() } } // let it converge

        for (device in listOf(a, b, c)) {
            val summary = device.syncOk()
            assertEquals(0, summary.recordsPushed, "${device.name} keeps pushing after everything converged (ping-pong)")
            assertEquals(0, summary.audioDownloaded, device.name)
            assertEquals(0, summary.audioUploaded, device.name)
            assertEquals(0, summary.conflictsLost, device.name)
        }
        for (device in listOf(a, b, c)) {
            assertEquals(setOf("aaaaaaaaaaa", "bbbbbbbbbbb", "ccccccccccc"), device.songTitles().keys, device.name)
            assertSameElements(listOf("Liked Songs", "Mix", "Other"), device.playlistNames(), device.name)
            assertEquals("Aqua", device.prefs.accent.value, device.name)
            assertEquals(LibrarySort.TITLE, device.prefs.librarySort.value, device.name)
        }
    }

    @Test
    fun `audio waits for an unmetered connection and the playlist entry follows it`() = withSync { hub, (a, b), _ ->
        a.pairOk(hub)
        b.pairOk(hub)
        a.addSong("aaaaaaaaaaa")
        a.createPlaylist("Mix")
        a.addToPlaylist("Mix", "aaaaaaaaaaa")
        a.syncOk()

        b.metered = true
        val onMobileData = b.syncOk()
        assertEquals(1, onMobileData.waitingForAudio)
        assertEquals(0, onMobileData.audioDownloaded)
        assertTrue(b.songTitles().isEmpty(), "no audio over mobile data, so no half-song either")
        assertEquals(listOf("Mix"), b.playlistNames(), "the rest of the library does arrive")

        b.metered = false
        val onWifi = b.syncOk()

        assertEquals(1, onWifi.audioDownloaded)
        assertEquals(0, onWifi.waitingForAudio)
        assertEquals(listOf("aaaaaaaaaaa"), b.playlistSongs("Mix"), "the entry that depended on the song is applied once the song is there")
    }

    @Test
    fun `the wifi-only setting can be turned off`() = withSync { hub, (a, b), _ ->
        a.pairOk(hub)
        b.pairOk(hub)
        a.addSong("aaaaaaaaaaa")
        a.syncOk()

        b.metered = true
        b.wifiOnly = false
        val summary = b.syncOk()

        assertEquals(1, summary.audioDownloaded)
        assertEquals(setOf("aaaaaaaaaaa"), b.songTitles().keys)
    }

    @Test
    fun `an interrupted download resumes from what was already received`() = withSync { hub, (a, b), _ ->
        a.pairOk(hub)
        b.pairOk(hub)
        val audio = a.audioBytes("aaaaaaaaaaa", size = 200_000)
        a.addSong("aaaaaaaaaaa", bytes = audio)
        a.syncOk()
        // An earlier attempt got the first part before the connection dropped.
        File(b.musicDir, ".aaaaaaaaaaa.m4a.sync-part").writeBytes(audio.copyOfRange(0, 80_000))

        val summary = b.syncOk()

        assertEquals(1, summary.audioDownloaded)
        assertContentEquals(audio, b.fileBytes("aaaaaaaaaaa"))
        assertFalse(File(b.musicDir, ".aaaaaaaaaaa.m4a.sync-part").exists(), "no partial file may be left behind")
    }

    @Test
    fun `a corrupt partial download is thrown away and the song still arrives intact`() = withSync { hub, (a, b), _ ->
        a.pairOk(hub)
        b.pairOk(hub)
        val audio = a.audioBytes("aaaaaaaaaaa", size = 200_000)
        a.addSong("aaaaaaaaaaa", bytes = audio)
        a.syncOk()
        // The leftover partial file does not match the real start of the audio. Resuming from it produces
        // a file that fails the hash check, so it must be discarded, never installed as the song.
        File(b.musicDir, ".aaaaaaaaaaa.m4a.sync-part").writeBytes(ByteArray(80_000) { 0x55 })

        val summary = b.syncOk()

        // The first attempt fails the check and deletes the partial file; the pass's retry then downloads cleanly.
        // Had the bad prefix been trusted, no verified file could ever have been produced.
        assertContentEquals(audio, b.fileBytes("aaaaaaaaaaa"), "the song must be byte for byte the real audio")
        assertEquals(1, summary.audioDownloaded, "only the successful download counts")
        assertEquals(0, summary.waitingForAudio)
        assertFalse(File(b.musicDir, ".aaaaaaaaaaa.m4a.sync-part").exists(), "no partial file may be left behind")
    }

    @Test
    fun `audio that is corrupt on the hub never becomes a song`() = withSync { hub, (a, b), _ ->
        a.pairOk(hub)
        b.pairOk(hub)
        a.addSong("aaaaaaaaaaa")
        a.syncOk()
        // Damage the hub's copy after the song's record (which carries the true hash) was published.
        File(hub.host.config.blobDir, "aaaaaaaaaaa.m4a").writeBytes(ByteArray(20_000) { 0x11 })

        val summary = b.syncOk()

        assertTrue(b.songTitles().isEmpty(), "audio that does not match its hash must not be installed")
        assertEquals(1, summary.waitingForAudio, "it stays pending so a later sync can try again")
        assertEquals(0, summary.audioDownloaded)
        assertNull(b.fileBytes("aaaaaaaaaaa"))
        assertFalse(File(b.musicDir, "aaaaaaaaaaa.m4a").exists())
        assertFalse(File(b.musicDir, ".aaaaaaaaaaa.m4a.sync-part").exists())
    }

    @Test
    fun `a restored database re-adopts the audio already on disk instead of downloading it again`() = withSync { hub, (a, b), clock ->
        a.pairOk(hub)
        b.pairOk(hub)
        a.addSong("aaaaaaaaaaa")
        a.addSong("bbbbbbbbbbb")
        a.createPlaylist("Mix")
        a.addToPlaylist("Mix", "bbbbbbbbbbb")
        a.syncOk()
        b.syncOk()

        // B's database is lost and replaced by an empty one, but its music folder and sync credentials survive.
        val restored = TestDevice("B-restored", clock, sharedMusicDir = b.musicDir, sharedCredentials = b.credentials)
        try {
            val summary = restored.syncOk()

            assertEquals(0, summary.audioDownloaded, "the audio is already on disk")
            assertEquals(setOf("aaaaaaaaaaa", "bbbbbbbbbbb"), restored.songTitles().keys)
            assertEquals(listOf("bbbbbbbbbbb"), restored.playlistSongs("Mix"))
        } finally {
            restored.close()
        }
    }

    @Test
    fun `preferences sync but secrets and device specific settings do not`() = withSync { hub, (a, b), _ ->
        a.pairOk(hub)
        b.pairOk(hub)
        a.prefs.setAccent("Magenta")
        a.prefs.setArtworkBackdrop(false)
        a.prefs.addRecentSearch("daft punk")
        a.prefs.setAiEngine(com.crazyman28.musicapp.data.settings.AiEngine.ON_DEVICE) // depends on what the phone can run
        a.prefs.setActiveLocalModel("some-model")
        a.prefs.notificationPermissionAsked = true
        a.syncOk()

        b.syncOk()

        assertEquals("Magenta", b.prefs.accent.value)
        assertEquals(false, b.prefs.artworkBackdrop.value)
        assertEquals(listOf("daft punk"), b.prefs.recentSearches.value)
        assertEquals(com.crazyman28.musicapp.data.settings.AiEngine.CLOUD, b.prefs.aiEngine.value, "the AI engine is device specific")
        assertNull(b.prefs.activeLocalModel.value)
        assertFalse(b.prefs.notificationPermissionAsked)

        val prefKeys = TestHubInspection.recordKeys(hub.host, RecordTypes.PREF)
        assertSameElements(SyncedPreferences.KEYS, prefKeys, "exactly the allowlisted preferences, nothing else, may reach the hub")
    }

    @Test
    fun `theme and the Discord sharing choice sync, but the Discord sign-in stays on its device`() = withSync { hub, (a, b), _ ->
        a.pairOk(hub)
        b.pairOk(hub)
        a.prefs.setThemeMode(com.crazyman28.musicapp.data.settings.ThemeMode.LIGHT)
        a.prefs.setDiscordPresenceEnabled(true)
        a.prefs.setDiscordLinked(true)
        a.syncOk()

        b.syncOk()

        assertEquals(com.crazyman28.musicapp.data.settings.ThemeMode.LIGHT, b.prefs.themeMode.value)
        assertTrue(b.prefs.discordPresenceEnabled.value)
        assertFalse(b.prefs.discordLinked.value, "B never signed in to Discord, so it must not start sharing")
        assertFalse("discord_linked" in TestHubInspection.recordKeys(hub.host, RecordTypes.PREF))
    }

    @Test
    fun `a newer app's settings do not disturb an older app, and an older app's records still apply`() = withSync { hub, (a, b), clock ->
        a.pairOk(hub)
        b.pairOk(hub)
        // A future build syncs a pref this build has never heard of, plus a bad value for a known one.
        hub.host.store.push(
            "future-device",
            listOf(
                SyncRecord(RecordTypes.PREF, "some_future_setting", clock.advance(), "future-device", fields = buildJsonObject { put("value", "on") }),
                SyncRecord(RecordTypes.PREF, SyncedPreferences.THEME_MODE, clock.advance(), "future-device", fields = buildJsonObject { put("value", "SEPIA") }),
            ),
        )
        // ...while an old (protocol 1) app only ever sends the five original prefs.
        b.prefs.setAccent("Aqua")
        b.syncOk()

        a.syncOk()

        assertEquals("Aqua", a.prefs.accent.value, "records from an older app apply as before")
        assertEquals(com.crazyman28.musicapp.data.settings.ThemeMode.SYSTEM, a.prefs.themeMode.value, "an unknown value leaves the setting alone")
        assertFalse(a.prefs.discordPresenceEnabled.value, "nothing about Discord arrived, so it stays off")
        a.prefs.setAccent("Violet")
        a.syncOk() // and sync keeps working afterwards
        b.syncOk()
        assertEquals("Violet", b.prefs.accent.value)
    }

    @Test
    fun `api keys can never reach the hub`() = withSync { hub, (a), _ ->
        a.pairOk(hub)
        a.addSong("aaaaaaaaaaa")
        a.prefs.setAccent("Violet")
        a.syncOk()

        val everything = TestHubInspection.allRecordsAsText(hub.host)

        listOf("mistral", "youtube", "apikey", "api_key", "secure_prefs").forEach {
            assertFalse(it in everything.lowercase(), "'$it' must never appear in anything synced")
        }
    }

    @Test
    fun `ai chats sync, continue on another device, and delete together`() = withSync { hub, (a, b), clock ->
        a.pairOk(hub)
        b.pairOk(hub)
        val sessionId = a.db.chatSessionDao().insert(ChatSessionEntity(title = "Find me a song", createdAt = clock.advance(), updatedAt = clock.millis))
        a.db.chatMessageDao().insert(ChatMessageEntity(sessionId = sessionId, role = "user", content = "something upbeat", createdAt = clock.advance()))
        a.db.chatMessageDao().insert(ChatMessageEntity(sessionId = sessionId, role = "assistant", content = "How about this?", createdAt = clock.advance()))
        a.syncOk()
        b.syncOk()

        val onB = b.db.syncDao().allChatSessions().single()
        assertEquals("Find me a song", onB.title)
        assertEquals(listOf("something upbeat", "How about this?"), b.db.chatMessageDao().listForSession(onB.id).map { it.content })

        b.db.chatMessageDao().insert(ChatMessageEntity(sessionId = onB.id, role = "user", content = "another one", createdAt = clock.advance()))
        b.syncOk()
        a.syncOk()
        assertEquals(3, a.db.chatMessageDao().listForSession(sessionId).size)

        a.db.chatSessionDao().delete(sessionId)
        a.syncOk()
        b.syncOk()
        assertTrue(b.db.syncDao().allChatSessions().isEmpty())
        assertTrue(b.db.syncDao().allChatMessages().isEmpty())
    }

    @Test
    fun `every record that is applied reads back identically, so applying never looks like a local edit`() = withSync { hub, (a, b), _ ->
        a.pairOk(hub)
        b.pairOk(hub)
        a.addSong("aaaaaaaaaaa")
        a.createPlaylist("Mix")
        a.addToPlaylist("Mix", "aaaaaaaaaaa")
        a.like("aaaaaaaaaaa")
        a.addLabel("Gym", "aaaaaaaaaaa")
        a.prefs.setAccent("Aqua")
        a.syncOk()
        b.syncOk()

        val mapper = RecordMapper(b.db, b.prefs, SyncedPreferences(b.prefs))
        val snapshot = mapper.snapshot()

        assertTrue(snapshot.rows.size >= 8, "expected a song, playlists, entries, a label and preferences, got ${snapshot.rows.keys}")
        for ((id, row) in snapshot.rows) {
            val one = mapper.readOne(id)
            assertNotNull(one, "readOne found nothing for $id")
            assertEquals(row.fingerprint, one.fingerprint, "snapshot and readOne disagree about $id, so applying it would look like an edit")
        }
        val states = b.db.syncDao().statesOfAllTypes()
        assertTrue(states.none { it.dirty }, "nothing should be waiting to be sent after a clean sync: ${states.filter { it.dirty }.map { it.recordType to it.recordKey }}")
    }
}
