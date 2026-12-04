package com.crazyman28.musicapp.sync

import com.crazyman28.musicapp.data.db.AppDatabase
import com.crazyman28.musicapp.data.db.SyncMetaEntity
import com.crazyman28.musicapp.data.db.SyncStateEntity
import com.crazyman28.musicapp.data.repository.PlaylistRepository
import com.crazyman28.musicapp.data.settings.AppPreferences
import com.crazyman28.musicapp.sync.protocol.BlobNames
import com.crazyman28.musicapp.sync.protocol.HubAddress
import com.crazyman28.musicapp.sync.protocol.PairingLink
import com.crazyman28.musicapp.sync.protocol.Protocol
import com.crazyman28.musicapp.sync.protocol.PushStatus
import com.crazyman28.musicapp.sync.protocol.RecordClock
import com.crazyman28.musicapp.sync.protocol.RecordTypes
import com.crazyman28.musicapp.sync.protocol.RecordVersion
import com.crazyman28.musicapp.sync.protocol.SongAudio
import com.crazyman28.musicapp.sync.protocol.SyncJson
import com.crazyman28.musicapp.sync.protocol.SyncRecord
import java.io.File
import java.io.IOException
import java.util.UUID
import java.util.concurrent.atomic.AtomicLong
import kotlinx.coroutines.CancellationException
import kotlinx.coroutines.flow.MutableStateFlow
import kotlinx.coroutines.flow.StateFlow
import kotlinx.coroutines.flow.asStateFlow
import kotlinx.coroutines.flow.update
import kotlinx.coroutines.sync.Mutex
import kotlinx.coroutines.sync.withLock
import kotlinx.coroutines.yield
import kotlinx.serialization.json.JsonObject
import kotlinx.serialization.json.buildJsonObject
import kotlinx.serialization.json.put

/** What the sync UI shows. */
data class SyncState(
    val running: Boolean = false,
    /** A short description of what the current pass is doing. */
    val phase: String? = null,
    val lastOutcome: SyncOutcome? = null,
    /** When the last pass completed successfully (epoch millis), if ever. */
    val lastSuccessAt: Long? = null,
)

/** What the coordinator needs from the engine; a seam so scheduling can be tested without a hub. */
interface SyncRunner {
    val isConnected: Boolean

    suspend fun runOnce(): SyncOutcome
}

/** How a computer that hosts the hub itself becomes a client of it; a seam so the host can be tested without a database. */
interface SyncConnectionManager {
    fun connection(): HubConnection?

    suspend fun adopt(connection: HubConnection)

    suspend fun disconnect(tellHub: Boolean = true)
}

/**
 * Keeps this device's library in step with its hub: songs and their audio, playlists, liked songs,
 * labels, AI chats and the non-secret preferences.
 *
 * A pass ([runOnce]) goes in a fixed order, and the order matters:
 *  1. **Detect local changes** (before anything is pulled). An edit made offline is stamped now, so it
 *     beats a remote edit that happened earlier; pulling first would silently overwrite it.
 *  2. **Pull** the hub's changes and apply them. Records win or lose by version (later edit wins).
 *  3. **Retry** records that could not be applied yet (a playlist entry whose song's audio is still
 *     downloading, or audio held back by the Wi-Fi-only setting).
 *  4. **Push** local changes. A song's audio is uploaded *before* its record, so no other device ever
 *     sees a song it cannot download.
 *
 * Passes never overlap. A failure part-way is safe to repeat: every step is idempotent and progress
 * (the cursor, per-record state) is saved as it goes.
 */
class SyncEngine(
    private val db: AppDatabase,
    private val playlistRepository: PlaylistRepository,
    private val appPreferences: AppPreferences,
    private val credentials: SyncCredentialStore,
    private val musicPaths: MusicLibraryPaths,
    private val network: NetworkPolicy = NetworkPolicy.Unmetered,
    private val policy: () -> SyncPolicy = { SyncPolicy() },
    private val now: () -> Long = System::currentTimeMillis,
    private val apiFactory: (baseUrl: String, fingerprint: String, token: String?) -> HubApi =
        { baseUrl, fingerprint, token -> HubApi(baseUrl, fingerprint, token) },
) : SyncRunner, SyncConnectionManager {
    private val syncDao = db.syncDao()
    private val syncedPreferences = SyncedPreferences(appPreferences)
    private val mapper = RecordMapper(db, appPreferences, syncedPreferences, now)
    private val index = BlobIndex(syncDao)
    private val blobs = BlobTransfer(index, musicPaths)
    private val applier = RecordApplier(db, playlistRepository, appPreferences, mapper, syncedPreferences, musicPaths, index, now)
    private val mutex = Mutex()
    private val _state = MutableStateFlow(SyncState())

    val state: StateFlow<SyncState> = _state.asStateFlow()

    private val _connection = MutableStateFlow(HubConnection.fromJson(credentials.connectionJson))

    /** The hub this device is paired with, or null. Changes when pairing, disconnecting or adopting a connection. */
    val connectionState: StateFlow<HubConnection?> = _connection.asStateFlow()

    /**
     * Test seam: runs between the pull and the push of a pass, which is the moment another device's
     * newer edit can land and make a push lose. Production code never sets it.
     */
    internal var beforePush: (suspend () -> Unit)? = null

    override fun connection(): HubConnection? = HubConnection.fromJson(credentials.connectionJson)

    override val isConnected: Boolean get() = connection() != null

    private fun store(connection: HubConnection?) {
        credentials.connectionJson = connection?.toJson()
        _connection.value = connection
    }

    /**
     * Uses [connection] as this device's hub without pairing over the network. For a computer that hosts
     * the hub itself and is also a client of it: the device was registered in the hub directly.
     */
    override suspend fun adopt(connection: HubConnection) = mutex.withLock {
        resetBookkeeping()
        store(connection)
        credentials.cursorJson = null
    }

    // ---- pairing -------------------------------------------------------------------------------------------

    /**
     * Pairs this device with the hub described by [link] (from a scanned QR code or a pasted link).
     * All of the link's addresses are tried at once; the certificate must match the pinned
     * fingerprint, so a stranger's server on the same network is refused.
     */
    suspend fun pair(link: PairingLink, deviceName: String, platform: String): PairResult = mutex.withLock {
        val selector = ConnectionSelector { address -> apiFactory(address.baseUrl, link.fingerprint, null).info() }
        val address = selector.select(link.addresses, link.hubId)
            ?: return PairResult.Failure("Couldn't reach \"${link.name}\". Check that it is running and that this device is on the same network, or on Tailscale.")
        val response = try {
            apiFactory(address.baseUrl, link.fingerprint, null).pair(link.token, deviceName, platform)
        } catch (e: HubApiException) {
            return PairResult.Failure(
                when (e.status) {
                    401 -> "That pairing code has already been used or has expired. Generate a new one on the host and try again."
                    429 -> "Too many failed attempts. Wait a few minutes and try again."
                    else -> e.message ?: "The hub refused to pair."
                },
            )
        } catch (e: IOException) {
            return PairResult.Failure("Lost the connection to \"${link.name}\" while pairing. Try again.")
        }
        if (response.hubId != link.hubId) return PairResult.Failure("The hub's identity changed while pairing; nothing was saved.")

        val connection = HubConnection(
            hubId = link.hubId,
            kind = link.kind,
            name = response.hubName.ifBlank { link.name },
            fingerprint = link.fingerprint,
            addresses = link.addresses.map { it.toString() },
            deviceId = response.deviceId,
            deviceToken = response.deviceToken,
            lastGoodAddress = address.toString(),
        )
        resetBookkeeping()
        store(connection)
        credentials.cursorJson = null
        PairResult.Success(connection)
    }

    /**
     * Forgets the hub. The library on this device is left exactly as it is. When [tellHub] is true
     * the hub is also asked to remove this device (best effort: it may be unreachable).
     */
    override suspend fun disconnect(tellHub: Boolean) = mutex.withLock {
        val connection = connection()
        if (connection != null && tellHub) {
            runCatching {
                val addresses = connection.addresses.mapNotNull(HubAddress::parseOrNull)
                val selector = ConnectionSelector { address -> apiFactory(address.baseUrl, connection.fingerprint, null).info() }
                selector.select(addresses, connection.hubId, connection.lastGoodAddress?.let(HubAddress::parseOrNull))?.let {
                    apiFactory(it.baseUrl, connection.fingerprint, connection.deviceToken).removeThisDevice()
                }
            }
        }
        store(null)
        credentials.cursorJson = null
        resetBookkeeping()
        _state.value = SyncState()
    }

    // ---- a sync pass ----------------------------------------------------------------------------------------

    override suspend fun runOnce(): SyncOutcome = mutex.withLock {
        val connection = connection() ?: return NotConnectedAfter()
        _state.update { it.copy(running = true, phase = "Connecting") }
        val outcome: SyncOutcome = try {
            pass(connection)
        } catch (e: CancellationException) {
            _state.update { it.copy(running = false, phase = null) }
            throw e
        } catch (e: HubApiException) {
            if (e.isUnauthorized) SyncOutcome.Revoked else SyncOutcome.Failed(e.message ?: "The hub reported an error")
        } catch (e: IOException) {
            SyncOutcome.Offline(e.message ?: "Lost the connection to the hub")
        } catch (e: Exception) {
            SyncOutcome.Failed(e.message ?: e::class.simpleName ?: "Sync failed")
        }
        _state.update {
            it.copy(
                running = false,
                phase = null,
                lastOutcome = outcome,
                lastSuccessAt = if (outcome is SyncOutcome.Success) now() else it.lastSuccessAt,
            )
        }
        outcome
    }

    private fun NotConnectedAfter(): SyncOutcome = SyncOutcome.NotConnected

    private class Counters {
        var pulled = 0
        var pushed = 0
        var audioDownloaded = 0
        var audioUploaded = 0
        var conflictsLost = 0
    }

    private suspend fun pass(connection: HubConnection): SyncOutcome {
        val epoch = ensureEpoch()
        var cursor = SyncCursor.fromJson(credentials.cursorJson)?.takeIf { it.epoch == epoch && it.hubId == connection.hubId }
        if (cursor == null) {
            // First pass with this hub, or the database was restored or wiped while the cursor survived:
            // a stale cursor would skip changes, so start from the beginning.
            syncDao.clearStates()
            syncDao.markAllBlobsNotOnHub()
            cursor = SyncCursor(epoch, connection.hubId, 0)
        }

        setPhase("Looking for ${connection.name}")
        val addresses = connection.addresses.mapNotNull(HubAddress::parseOrNull)
        // Every answer comes from our hub (the pinned certificate guarantees it), and each carries the hub's clock.
        val skew = AtomicLong(NO_SKEW)
        val selector = ConnectionSelector { address ->
            val sent = now()
            val info = apiFactory(address.baseUrl, connection.fingerprint, null).info()
            skew.set((sent + now()) / 2 - info.serverTime)
            info
        }
        val address = selector.select(addresses, connection.hubId, connection.lastGoodAddress?.let(HubAddress::parseOrNull))
            ?: return SyncOutcome.Offline("Can't reach ${connection.name} right now")
        if (address.toString() != connection.lastGoodAddress) {
            store(connection.copy(lastGoodAddress = address.toString()))
        }
        val api = apiFactory(address.baseUrl, connection.fingerprint, connection.deviceToken)
        val clock = RecordClock(wallClock = now, initialFloor = syncDao.meta(META_CLOCK_FLOOR)?.toLongOrNull() ?: 0L)
        val counters = Counters()

        try {
            setPhase("Checking this device for changes")
            syncDao.backfillPlaylistSyncIds()
            syncDao.backfillChatSessionSyncIds()
            syncDao.backfillChatMessageSyncIds()
            detectLocalChanges(connection.deviceId, clock)

            setPhase("Receiving changes")
            pull(api, cursor, clock, counters)
            retryUnapplied(api, counters)
            // Applying remote records can change identities (a local playlist adopting the hub's playlist of the
            // same name re-keys it and its entries), which are only visible as new records now. The first
            // detection already protected local edits from the pull, so this one just picks up the residue.
            detectLocalChanges(connection.deviceId, clock)

            beforePush?.invoke()
            setPhase("Sending changes")
            push(api, connection.deviceId, clock, counters)
        } finally {
            // Even a failed pass may have advanced the clock; never let a later pass stamp below it.
            syncDao.putMeta(SyncMetaEntity(META_CLOCK_FLOOR, clock.floor().toString()))
        }

        val waiting = syncDao.unappliedStates().count { it.recordType == RecordTypes.SONG && !it.deleted }
        return SyncOutcome.Success(
            SyncSummary(
                counters.pulled, counters.pushed, counters.audioDownloaded, counters.audioUploaded, waiting, counters.conflictsLost,
                clockSkewMs = skew.get().takeIf { it != NO_SKEW },
            ),
        )
    }

    // ---- 1. local changes ----------------------------------------------------------------------------------------

    /** Compares the tables with what was last synced and marks differences dirty. */
    private suspend fun detectLocalChanges(deviceId: String, clock: RecordClock) {
        val snapshot = mapper.snapshot()
        val states = HashMap<RecordId, SyncStateEntity>()
        for (state in syncDao.statesOfAllTypes()) states[RecordId(state.recordType, state.recordKey)] = state

        val changed = ArrayList<SyncStateEntity>()
        for ((id, row) in snapshot.rows) {
            val state = states[id]
            when {
                // Never synced: stamp it with its own creation time, not "now" (see LocalRow). Later edits must
                // still stamp above it even if this device's clock was ahead when the row was made, so the
                // clock learns the stamp (bounded: a corrupt far-future date must not poison every edit).
                state == null -> {
                    clock.observe(row.naturalTs.coerceAtMost(now() + Protocol.MAX_FUTURE_SKEW_MS))
                    changed += newState(id, row.naturalTs, deviceId, fingerprint = row.fingerprint)
                }
                // Deleted earlier (here or elsewhere) and now back: a fresh decision, so it wins over the tombstone.
                state.deleted -> changed += newState(id, clock.next(), deviceId, fingerprint = row.fingerprint)
                state.fingerprint != row.fingerprint -> changed += newState(id, clock.next(), deviceId, fingerprint = row.fingerprint)
            }
        }
        for ((id, state) in states) {
            // Gone locally: a delete, unless it was never applied here, is deliberately ignored, or only
            // looks gone because it cannot be described right now (a song whose file is missing).
            if (!state.deleted && state.applied && state.fingerprint != IGNORED && id !in snapshot.rows && id !in snapshot.skipped) {
                changed += SyncStateEntity(id.type, id.key, clock.next(), deviceId, deleted = true, dirty = true, applied = true, fingerprint = "")
            }
        }
        if (changed.isNotEmpty()) syncDao.upsertStates(changed)
    }

    private fun newState(id: RecordId, modifiedAt: Long, deviceId: String, fingerprint: String) =
        SyncStateEntity(id.type, id.key, modifiedAt.coerceAtLeast(0), deviceId, deleted = false, dirty = true, applied = true, fingerprint = fingerprint)

    // ---- 2. pull ---------------------------------------------------------------------------------------------------

    private suspend fun pull(api: HubApi, start: SyncCursor, clock: RecordClock, counters: Counters) {
        var cursor = start
        while (true) {
            val page = api.changes(cursor.seq, PAGE_SIZE)
            if (page.resetRequired && cursor.seq > 0) {
                // Reserved: the hub no longer trusts our cursor. Start over; applying everything again is idempotent.
                cursor = cursor.copy(seq = 0)
                continue
            }
            // Dependencies first within a page (a playlist before its entries); the hub's order is kept within a kind.
            for (record in page.records.sortedBy { RecordMapper.dependencyRank(it.type) }) {
                clock.observe(record.modifiedAt)
                counters.pulled++
                val local = syncDao.state(record.type, record.key)
                // Equal or older than what we already have (including our own pushes coming back): nothing to do.
                if (local != null && !record.version.isNewerThan(RecordVersion(local.modifiedAt, local.deviceId))) continue
                syncDao.upsertStates(listOf(applyRemote(record, api, counters)))
                yield()
            }
            val advanced = page.nextSeq > cursor.seq
            cursor = cursor.copy(seq = maxOf(cursor.seq, page.nextSeq))
            credentials.cursorJson = cursor.toJson()
            if (!page.hasMore || !advanced) break
        }
    }

    /** Applies one remote record (it already won) and returns the state to remember for it. */
    private suspend fun applyRemote(record: SyncRecord, api: HubApi, counters: Counters): SyncStateEntity {
        if (record.deleted) {
            applier.applyDelete(record.type, record.key)
            return SyncStateEntity(record.type, record.key, record.modifiedAt, record.deviceId, deleted = true, dirty = false, applied = true, fingerprint = "")
        }
        val result = applier.apply(record.type, record.key, record.fields) { videoId, audio -> fetchAudio(api, videoId, audio, counters) }
        return when (result) {
            is ApplyResult.Applied ->
                SyncStateEntity(record.type, record.key, record.modifiedAt, record.deviceId, deleted = false, dirty = false, applied = true, fingerprint = result.fingerprint)
            ApplyResult.Pending ->
                // Remember the data so it can be retried without asking the hub again.
                SyncStateEntity(
                    record.type, record.key, record.modifiedAt, record.deviceId, deleted = false, dirty = false, applied = false,
                    fingerprint = "", pendingPayload = SyncJson.encodeToString(JsonObject.serializer(), record.fields),
                )
            ApplyResult.Ignored ->
                SyncStateEntity(record.type, record.key, record.modifiedAt, record.deviceId, deleted = false, dirty = false, applied = true, fingerprint = IGNORED)
        }
    }

    private suspend fun fetchAudio(api: HubApi, videoId: String, audio: SongAudio, counters: Counters): File? {
        if (policy().wifiOnly && network.isMetered()) return null
        setPhase("Downloading songs")
        return try {
            blobs.fetch(api, videoId, audio).also { counters.audioDownloaded++ }
        } catch (e: HubApiException) {
            if (e.isUnauthorized) throw e
            null // missing on the hub or refused: stays pending, retried next pass
        } catch (e: IOException) {
            null // offline or corrupt: stays pending (a corrupt partial file was already removed)
        }
    }

    // ---- 3. retry ----------------------------------------------------------------------------------------------------

    private suspend fun retryUnapplied(api: HubApi, counters: Counters) {
        val pending = syncDao.unappliedStates()
            .filter { !it.deleted && it.pendingPayload != null }
            .sortedBy { RecordMapper.dependencyRank(it.recordType) }
        for (state in pending) {
            val fields = runCatching { SyncJson.decodeFromString(JsonObject.serializer(), state.pendingPayload!!) }.getOrNull()
            if (fields == null) {
                syncDao.upsertStates(listOf(state.copy(applied = true, fingerprint = IGNORED, pendingPayload = null)))
                continue
            }
            when (val result = applier.apply(state.recordType, state.recordKey, fields) { videoId, audio -> fetchAudio(api, videoId, audio, counters) }) {
                is ApplyResult.Applied -> syncDao.upsertStates(listOf(state.copy(applied = true, fingerprint = result.fingerprint, pendingPayload = null)))
                ApplyResult.Ignored -> syncDao.upsertStates(listOf(state.copy(applied = true, fingerprint = IGNORED, pendingPayload = null)))
                ApplyResult.Pending -> Unit
            }
            yield()
        }
    }

    // ---- 4. push -----------------------------------------------------------------------------------------------------

    private suspend fun push(api: HubApi, deviceId: String, clock: RecordClock, counters: Counters) {
        val attempted = HashSet<RecordId>()
        while (true) {
            val dirty = syncDao.dirtyStates(PUSH_BATCH).filter { RecordId(it.recordType, it.recordKey) !in attempted }
            if (dirty.isEmpty()) break
            dirty.forEach { attempted += RecordId(it.recordType, it.recordKey) }
            val snapshot = mapper.snapshot()

            val outgoing = ArrayList<Triple<SyncStateEntity, SyncRecord, String>>()
            for (state in dirty) {
                val id = RecordId(state.recordType, state.recordKey)
                if (state.deleted) {
                    outgoing += Triple(state, SyncRecord(state.recordType, state.recordKey, state.modifiedAt, deviceId, deleted = true), "")
                    continue
                }
                // Changed or removed since detection: the next pass sorts it out.
                val row = snapshot.rows[id] ?: continue
                val fields = if (state.recordType == RecordTypes.SONG) songFieldsWithAudio(api, state.recordKey, row, counters) ?: continue else row.fields
                outgoing += Triple(state, SyncRecord(state.recordType, state.recordKey, state.modifiedAt, deviceId, fields = fields), row.fingerprint)
            }
            if (outgoing.isEmpty()) continue

            val response = api.push(outgoing.map { it.second })
            val updates = ArrayList<SyncStateEntity>()
            for ((index, result) in response.results.withIndex()) {
                val (state, _, fingerprint) = outgoing[index]
                when (result.status) {
                    PushStatus.ACCEPTED -> {
                        counters.pushed++
                        updates += state.copy(dirty = false, fingerprint = if (state.deleted) "" else fingerprint)
                    }
                    PushStatus.SUPERSEDED -> {
                        counters.conflictsLost++
                        val winner = result.winner
                        if (winner != null) {
                            clock.observe(winner.modifiedAt)
                            updates += applyRemote(winner, api, counters)
                        } else {
                            updates += state.copy(dirty = false)
                        }
                    }
                }
            }
            syncDao.upsertStates(updates)

            // The hub knows these songs but lost their audio (restored from a backup, say): send it again.
            for (name in response.needBlobs) uploadNeededBlob(api, name, counters)
            yield()
        }
    }

    /**
     * A song's record with its audio described, after making sure the hub has the audio. Null when the
     * audio cannot be uploaded right now: the record then stays dirty and is retried, so the hub never
     * announces a song other devices cannot download.
     */
    private suspend fun songFieldsWithAudio(api: HubApi, videoId: String, row: LocalRow, counters: Counters): JsonObject? {
        val song = db.songDao().findBySourceVideoId(videoId) ?: return null
        val file = mapper.songFile(song) ?: return null
        val ext = song.sourceFormat
        val sha = index.sha256(videoId, ext, file)
        setPhase("Uploading ${song.title}")
        try {
            if (blobs.ensureOnHub(api, videoId, ext, file)) counters.audioUploaded++
        } catch (e: HubApiException) {
            if (e.isUnauthorized) throw e
            return null
        } catch (e: IOException) {
            return null
        }
        return buildJsonObject {
            for ((name, value) in row.fields) {
                if (name == "audio") put("audio", buildJsonObject { put("ext", ext); put("bytes", file.length()); put("sha256", sha) }) else put(name, value)
            }
        }
    }

    private suspend fun uploadNeededBlob(api: HubApi, name: String, counters: Counters) {
        val (videoId, ext) = BlobNames.parse(name) ?: return
        val song = db.songDao().findBySourceVideoId(videoId) ?: return
        val file = mapper.songFile(song)?.takeIf { song.sourceFormat == ext } ?: return
        try {
            if (blobs.ensureOnHub(api, videoId, ext, file, force = true)) counters.audioUploaded++
        } catch (e: HubApiException) {
            if (e.isUnauthorized) throw e
        } catch (e: IOException) {
            // Offline mid-way; the hub reports it as needed again next time.
        }
    }

    // ---- helpers ----------------------------------------------------------------------------------------------------------

    private suspend fun ensureEpoch(): String =
        syncDao.meta(META_DB_EPOCH) ?: UUID.randomUUID().toString().also { syncDao.putMeta(SyncMetaEntity(META_DB_EPOCH, it)) }

    /** Forgets what was synced, e.g. when switching hubs. The library itself is untouched. */
    private suspend fun resetBookkeeping() {
        syncDao.clearStates()
        syncDao.markAllBlobsNotOnHub()
        syncDao.deleteMeta(META_CLOCK_FLOOR)
    }

    private fun setPhase(phase: String) {
        _state.update { it.copy(phase = phase) }
    }

    private companion object {
        const val META_DB_EPOCH = "dbEpoch"
        const val META_CLOCK_FLOOR = "hlcFloor"
        const val PAGE_SIZE = 500
        const val PUSH_BATCH = 200
        const val NO_SKEW = Long.MIN_VALUE

        /** Marks a record this version cannot use, so it is neither retried nor mistaken for a local delete. */
        const val IGNORED = "ignored"
    }
}
