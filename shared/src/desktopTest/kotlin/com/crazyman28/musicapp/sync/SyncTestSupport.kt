package com.crazyman28.musicapp.sync

import com.crazyman28.musicapp.data.db.LabelEntity
import com.crazyman28.musicapp.data.db.SongEntity
import com.crazyman28.musicapp.data.db.SongLabelCrossRef
import com.crazyman28.musicapp.data.db.TestDatabase
import com.crazyman28.musicapp.data.repository.PlaylistRepository
import com.crazyman28.musicapp.data.settings.AppPreferences
import com.crazyman28.musicapp.data.settings.KeyValueStore
import com.crazyman28.musicapp.relay.HubConfig
import com.crazyman28.musicapp.relay.HubHost
import com.crazyman28.musicapp.sync.protocol.HubAddress
import com.crazyman28.musicapp.sync.protocol.HubKind
import com.crazyman28.musicapp.sync.protocol.PairingLink
import com.crazyman28.musicapp.sync.protocol.SyncRecord
import java.io.File
import java.net.ServerSocket
import java.nio.file.Files
import kotlin.test.assertEquals
import kotlin.test.assertIs

/**
 * One shared, controllable clock so every device and the hub agree on what "later" means. It starts an
 * hour in the future: the app's repositories stamp rows with the real clock, and those stamps must always
 * be older than anything this clock produces, or the order of events in a test would be a coin toss.
 */
internal class TestClock(var millis: Long = System.currentTimeMillis() + 3_600_000L) {
    fun now(): Long = millis

    fun advance(ms: Long = 1_000L): Long {
        millis += ms
        return millis
    }
}

internal class MemoryKeyValueStore : KeyValueStore {
    private val values = HashMap<String, Any?>()
    override fun getString(key: String, default: String?): String? = values[key] as String? ?: default
    override fun putString(key: String, value: String?) { values[key] = value }
    override fun getBoolean(key: String, default: Boolean): Boolean = values[key] as Boolean? ?: default
    override fun putBoolean(key: String, value: Boolean) { values[key] = value }
    override fun getLong(key: String, default: Long): Long = values[key] as Long? ?: default
    override fun putLong(key: String, value: Long) { values[key] = value }
}

/** A real hub on a loopback port, with the address its pairing links should carry. */
internal class TestHub(val clock: TestClock, private val directory: File = Files.createTempDirectory("sync-hub").toFile()) : AutoCloseable {
    val port: Int = ServerSocket(0).use { it.localPort }
    private val config = HubConfig(
        dataDir = directory,
        name = "Test hub",
        kind = HubKind.RELAY,
        port = port,
        bindHost = "127.0.0.1",
        publicAddresses = listOf(HubAddress("127.0.0.1", port)),
    )
    var host = HubHost(config, clock::now).also { it.start() }
        private set

    fun link(): PairingLink = host.createPairingLink()

    fun stop() = host.stop()

    /** Starts the same hub again from its data directory, as a restarted server would. */
    fun restart() {
        host.close()
        host = HubHost(config, clock::now).also { it.start() }
    }

    override fun close() {
        host.close()
        directory.deleteRecursively()
    }
}

/**
 * A complete app installation in miniature: its own database, music folder, preferences and sync
 * engine, behaving like a phone or a PC. The operations mirror what the app's screens do.
 */
internal class TestDevice(
    val name: String,
    val clock: TestClock,
    /** Share another device's music folder and credentials to model a database restored from a backup. */
    sharedMusicDir: File? = null,
    sharedCredentials: InMemorySyncCredentialStore? = null,
) : AutoCloseable {
    private val database = TestDatabase()
    val db = database.db
    val musicDir = sharedMusicDir ?: File(database.directory, "music").apply { mkdirs() }
    val store = MemoryKeyValueStore()
    val prefs = AppPreferences(store)
    val credentials = sharedCredentials ?: InMemorySyncCredentialStore()
    var metered = false
    var wifiOnly = true
    val playlists = PlaylistRepository(db.playlistDao(), db.songDao(), db.playlistSongCrossRefDao(), prefs)

    var engine = newEngine()
        private set

    private fun newEngine() = SyncEngine(
        db = db,
        playlistRepository = playlists,
        appPreferences = prefs,
        credentials = credentials,
        musicPaths = { musicDir },
        network = { metered },
        policy = { SyncPolicy(wifiOnly = wifiOnly) },
        now = clock::now,
    )

    suspend fun pairWith(link: PairingLink): PairResult = engine.pair(link, name, "test")

    suspend fun sync(): SyncOutcome {
        clock.advance()
        return engine.runOnce()
    }

    /** Syncs and insists it worked. */
    suspend fun syncOk(): SyncSummary = assertIs<SyncOutcome.Success>(sync(), "sync of $name").summary

    // ---- what the user can do ----------------------------------------------------------------------------

    fun audioBytes(videoId: String, size: Int = 20_000): ByteArray = ByteArray(size) { ((it * 31 + videoId.hashCode()) % 251).toByte() }

    suspend fun addSong(videoId: String, title: String = "Song $videoId", bytes: ByteArray = audioBytes(videoId)): Long {
        val file = File(musicDir, "$videoId.m4a").apply { writeBytes(bytes) }
        return db.songDao().insert(
            SongEntity(
                title = title,
                artist = "Artist",
                sourceVideoId = videoId,
                localUri = file.toURI().toString(),
                durationMs = 0,
                addedAt = clock.advance(10),
                sourceFormat = "m4a",
            ),
        )
    }

    suspend fun songId(videoId: String): Long = db.songDao().findBySourceVideoId(videoId)!!.id

    suspend fun createPlaylist(name: String): Long = playlists.createPlaylist(name)

    suspend fun playlistId(name: String): Long = db.playlistDao().findByName(name)!!.id

    suspend fun addToPlaylist(playlist: String, videoId: String) = playlists.addSongToPlaylist(playlistId(playlist), songId(videoId))

    suspend fun like(videoId: String) = playlists.toggleLiked(songId(videoId))

    suspend fun deleteSong(videoId: String) = playlists.deleteSongAndFile(db.songDao().findBySourceVideoId(videoId)!!)

    suspend fun addLabel(label: String, videoId: String) {
        val labelId = db.labelDao().findByName(label)?.id ?: db.labelDao().insert(LabelEntity(name = label, createdAt = clock.advance(10)))
        db.labelDao().addSongLabel(SongLabelCrossRef(songId(videoId), labelId, clock.advance(10)))
    }

    // ---- what is on this device ---------------------------------------------------------------------------

    suspend fun songTitles(): Map<String, String> = db.songDao().getAllOnce().associate { it.sourceVideoId to it.title }

    suspend fun playlistNames(): List<String> = db.playlistDao().getAllOnce().map { it.name }.sorted()

    suspend fun playlistSongs(name: String): List<String> =
        db.playlistSongCrossRefDao().getSongsForPlaylistOnce(playlistId(name)).map { it.sourceVideoId }

    suspend fun likedSongs(): List<String> {
        val id = prefs.likedPlaylistId ?: return emptyList()
        return db.playlistSongCrossRefDao().getSongsForPlaylistOnce(id).map { it.sourceVideoId }
    }

    suspend fun labelsOf(videoId: String): List<String> = db.labelDao().labelsForSong(songId(videoId)).map { it.name }

    suspend fun fileBytes(videoId: String): ByteArray? {
        val song = db.songDao().findBySourceVideoId(videoId) ?: return null
        return runCatching { File(java.net.URI(song.localUri)).readBytes() }.getOrNull()
    }

    override fun close() {
        database.close()
    }
}

internal fun withSync(
    deviceNames: List<String> = listOf("A", "B"),
    block: suspend (hub: TestHub, devices: List<TestDevice>, clock: TestClock) -> Unit,
) {
    val clock = TestClock()
    TestHub(clock).use { hub ->
        val devices = deviceNames.map { TestDevice(it, clock) }
        try {
            kotlinx.coroutines.runBlocking { block(hub, devices, clock) }
        } finally {
            devices.forEach { it.close() }
        }
    }
}

internal suspend fun TestDevice.pairOk(hub: TestHub): HubConnection =
    assertIs<PairResult.Success>(pairWith(hub.link()), "pairing $name").connection

/** Pairs every device and runs one sync each, in order. */
internal suspend fun List<TestDevice>.pairAll(hub: TestHub) = forEach { it.pairOk(hub) }

internal fun assertSameElements(expected: Collection<String>, actual: Collection<String>, message: String? = null) =
    assertEquals(expected.sorted(), actual.sorted(), message)

/** Reads what the hub actually stores, to prove what did and did not leave the devices. */
internal object TestHubInspection {
    fun records(host: HubHost): List<SyncRecord> {
        val all = ArrayList<SyncRecord>()
        var since = 0L
        while (true) {
            val page = host.store.changesSince(since, 500)
            all += page.records
            since = page.nextSeq
            if (!page.hasMore) return all
        }
    }

    fun recordKeys(host: HubHost, type: String): List<String> = records(host).filter { it.type == type }.map { it.key }

    /** Every record, as one string, for "this must appear nowhere" checks. */
    fun allRecordsAsText(host: HubHost): String = records(host).joinToString("\n") { it.toString() }
}
