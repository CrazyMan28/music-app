package com.crazyman28.musicapp.relay

import androidx.sqlite.SQLiteConnection
import androidx.sqlite.SQLiteStatement
import androidx.sqlite.driver.bundled.BundledSQLiteDriver
import androidx.sqlite.execSQL
import com.crazyman28.musicapp.sync.protocol.ChangesResponse
import com.crazyman28.musicapp.sync.protocol.OwnerOnlyFiles
import com.crazyman28.musicapp.sync.protocol.PairResponse
import com.crazyman28.musicapp.sync.protocol.Protocol
import com.crazyman28.musicapp.sync.protocol.PushResult
import com.crazyman28.musicapp.sync.protocol.PushStatus
import com.crazyman28.musicapp.sync.protocol.RecordTypes
import com.crazyman28.musicapp.sync.protocol.RecordVersion
import com.crazyman28.musicapp.sync.protocol.SyncJson
import com.crazyman28.musicapp.sync.protocol.SyncRecord
import com.crazyman28.musicapp.sync.protocol.clampModifiedAt
import java.io.Closeable
import java.io.File
import java.security.MessageDigest
import java.security.SecureRandom
import java.util.Base64
import java.util.UUID
import java.util.concurrent.locks.ReentrantLock
import kotlin.concurrent.withLock
import kotlinx.serialization.encodeToString
import kotlinx.serialization.json.JsonObject

/** A device paired with this hub. */
data class DeviceInfo(
    val id: String,
    val name: String,
    val platform: String,
    val createdAt: Long,
    val lastSeenAt: Long,
    val revokedAt: Long?,
) {
    val isRevoked: Boolean get() = revokedAt != null
}

/** A push the hub refuses outright (as opposed to one record losing a conflict). */
class InvalidRecordException(message: String) : IllegalArgumentException(message)

/**
 * Everything the hub remembers, in one SQLite file: the synced records, the paired devices and the
 * pairing codes. It is schema-agnostic on purpose: a record is an opaque last-writer-wins entry
 * keyed by (type, key), so the hub never needs to know the app's database layout.
 *
 * Several processes may open the same file (the running server and the `pair` command), so it uses
 * WAL with a busy timeout, and every write happens in a transaction under one lock.
 */
class HubStore(
    dbFile: File,
    private val now: () -> Long = System::currentTimeMillis,
) : Closeable {
    private val lock = ReentrantLock()
    private val random = SecureRandom()
    private val connection: SQLiteConnection

    val hubId: String

    init {
        // The library's records (including AI chats) are in here, so other users on the machine must not read
        // them: a new data directory is 0700, and the database exists as 0600 before SQLite creates it
        // (its -wal and -shm files copy the main file's permissions).
        dbFile.absoluteFile.parentFile?.let(OwnerOnlyFiles::createDirectory)
        if (!dbFile.exists()) OwnerOnlyFiles.write(dbFile, ByteArray(0))
        connection = BundledSQLiteDriver().open(dbFile.absolutePath)
        connection.execSQL("PRAGMA journal_mode=WAL")
        connection.execSQL("PRAGMA busy_timeout=5000")
        connection.execSQL("PRAGMA synchronous=NORMAL")
        SCHEMA.forEach(connection::execSQL)
        hubId = metaGet(META_HUB_ID) ?: UUID.randomUUID().toString().also { metaPut(META_HUB_ID, it) }
    }

    // ---- meta ----------------------------------------------------------------------------------

    fun metaGet(key: String): String? = lock.withLock {
        connection.query("SELECT v FROM meta WHERE k = ?", { it.bindText(1, key) }) { it.getText(0) }.firstOrNull()
    }

    fun metaPut(key: String, value: String) = lock.withLock {
        connection.exec("INSERT INTO meta (k, v) VALUES (?, ?) ON CONFLICT(k) DO UPDATE SET v = excluded.v") {
            it.bindText(1, key)
            it.bindText(2, value)
        }
        Unit
    }

    // ---- pairing and devices -----------------------------------------------------------------------

    /** Makes a one-time pairing code, valid for [ttlMs]. Only its hash is stored. */
    fun createPairingToken(ttlMs: Long = Protocol.PAIRING_TOKEN_TTL_MS): String = lock.withLock {
        val token = randomToken(16)
        val current = now()
        // Housekeeping: codes that expired more than a day ago are of no use to anyone.
        connection.exec("DELETE FROM pairing_tokens WHERE expires_at < ?") { it.bindLong(1, current - DAY_MS) }
        connection.exec("INSERT INTO pairing_tokens (hash, expires_at, used_at) VALUES (?, ?, NULL)") {
            it.bindText(1, sha256Hex(token))
            it.bindLong(2, current + ttlMs)
        }
        token
    }

    /**
     * Exchanges a pairing code for a device token. Returns null when the code is unknown, already
     * used or expired (the caller must not say which). A code works exactly once: the claim is a
     * single conditional UPDATE, so two devices racing with the same code cannot both win.
     */
    fun redeemPairingToken(token: String, deviceName: String, platform: String): PairResponse? = lock.withLock {
        val claimed = transaction {
            connection.exec("UPDATE pairing_tokens SET used_at = ? WHERE hash = ? AND used_at IS NULL AND expires_at > ?") {
                it.bindLong(1, now())
                it.bindText(2, sha256Hex(token.trim()))
                it.bindLong(3, now())
            } == 1
        }
        if (claimed) newDevice(deviceName, platform) else null
    }

    /**
     * Withdraws a pairing code that has not been used yet, so "hide the code" on the host really ends its
     * validity instead of only removing it from the screen. True if a live code was withdrawn.
     */
    fun cancelPairingToken(token: String): Boolean = lock.withLock {
        connection.exec("UPDATE pairing_tokens SET used_at = ? WHERE hash = ? AND used_at IS NULL") {
            it.bindLong(1, now())
            it.bindText(2, sha256Hex(token.trim()))
        } == 1
    }

    /** Withdraws every pairing code that has not been used (for example when the host stops hosting). */
    fun cancelAllPairingTokens(): Int = lock.withLock {
        connection.exec("UPDATE pairing_tokens SET used_at = ? WHERE used_at IS NULL AND expires_at > ?") {
            it.bindLong(1, now())
            it.bindLong(2, now())
        }
    }

    /** Pairs the computer that hosts the hub with itself, without a code. */
    fun registerLocalDevice(name: String, platform: String = "desktop"): PairResponse = lock.withLock { newDevice(name, platform) }

    private fun newDevice(name: String, platform: String): PairResponse {
        val deviceId = UUID.randomUUID().toString()
        val deviceToken = randomToken(32)
        val current = now()
        connection.exec("INSERT INTO devices (id, name, platform, token_hash, created_at, last_seen_at, revoked_at) VALUES (?, ?, ?, ?, ?, ?, NULL)") {
            it.bindText(1, deviceId)
            it.bindText(2, name.trim().take(MAX_NAME).ifEmpty { "Device" })
            it.bindText(3, platform.trim().take(MAX_NAME).ifEmpty { "unknown" })
            it.bindText(4, sha256Hex(deviceToken))
            it.bindLong(5, current)
            it.bindLong(6, current)
        }
        return PairResponse(deviceId, deviceToken, hubId, metaGet(META_NAME) ?: "MusicApp hub")
    }

    /** The device a bearer token belongs to, or null for an unknown or revoked token. */
    fun authenticate(deviceToken: String): DeviceInfo? = lock.withLock {
        val device = connection.query(DEVICE_SELECT + " WHERE token_hash = ?", { it.bindText(1, sha256Hex(deviceToken)) }, ::readDevice).firstOrNull()
            ?: return@withLock null
        if (device.isRevoked) return@withLock null
        val current = now()
        if (current - device.lastSeenAt > LAST_SEEN_RESOLUTION_MS) {
            connection.exec("UPDATE devices SET last_seen_at = ? WHERE id = ?") {
                it.bindLong(1, current)
                it.bindText(2, device.id)
            }
        }
        device
    }

    fun devices(): List<DeviceInfo> = lock.withLock {
        connection.query(DEVICE_SELECT + " ORDER BY created_at ASC", {}, ::readDevice)
    }

    /**
     * Revokes by full id or an unambiguous prefix (the CLI prints short ids). A prefix must be at
     * least [MIN_ID_PREFIX] characters: otherwise a typo such as an empty argument would "unambiguously"
     * match the only remaining device and lock it out. True if a device was revoked.
     */
    fun revokeDevice(idOrPrefix: String): Boolean = lock.withLock {
        val active = devices().filter { !it.isRevoked }
        val target = active.firstOrNull { it.id == idOrPrefix }
            ?: idOrPrefix.takeIf { it.length >= MIN_ID_PREFIX }?.let { prefix -> active.filter { it.id.startsWith(prefix) }.singleOrNull() }
            ?: return@withLock false
        connection.exec("UPDATE devices SET revoked_at = ? WHERE id = ? AND revoked_at IS NULL") {
            it.bindLong(1, now())
            it.bindText(2, target.id)
        } == 1
    }

    // ---- records ---------------------------------------------------------------------------------------

    /**
     * Pull: records changed after [since], oldest first. Tombstones are never purged, so a device
     * that was offline for any length of time still learns about every delete. (They are a few
     * dozen bytes each. Purging them safely needs a protocol for telling stale devices to start
     * over, which is why [ChangesResponse.resetRequired] exists but this hub never sets it.)
     */
    fun changesSince(since: Long, limit: Int): ChangesResponse = lock.withLock {
        val pageSize = limit.coerceIn(1, Protocol.MAX_RECORDS_PER_PULL)
        val rows = connection.query(
            "SELECT type, key, modified_at, device_id, deleted, fields, seq FROM records WHERE seq > ? ORDER BY seq ASC LIMIT ?",
            { it.bindLong(1, since); it.bindLong(2, (pageSize + 1).toLong()) },
            ::readRecord,
        )
        val page = rows.take(pageSize)
        ChangesResponse(page, nextSeq = page.lastOrNull()?.seq ?: since, hasMore = rows.size > pageSize)
    }

    /**
     * Push: each record wins or loses by version (see [RecordVersion]); a loser reports the winner.
     * Records are validated up front and the whole push is one transaction, so a bad record rejects
     * the push without applying part of it. The authenticated device, not the record, decides who
     * authored a change.
     */
    fun push(deviceId: String, records: List<SyncRecord>): List<PushResult> = lock.withLock {
        if (records.size > Protocol.MAX_RECORDS_PER_PUSH) throw InvalidRecordException("Too many records in one push")
        val current = now()
        val prepared = records.map { record ->
            validate(record)
            record.copy(
                deviceId = deviceId,
                modifiedAt = clampModifiedAt(record.modifiedAt, current),
                fields = if (record.deleted) JsonObject(emptyMap()) else record.fields,
                seq = 0,
            )
        }
        transaction {
            prepared.map { incoming ->
                val existing = connection.query(
                    "SELECT type, key, modified_at, device_id, deleted, fields, seq FROM records WHERE type = ? AND key = ?",
                    { it.bindText(1, incoming.type); it.bindText(2, incoming.key) },
                    ::readRecord,
                ).firstOrNull()
                when {
                    existing == null || incoming.version.isNewerThan(existing.version) -> {
                        upsert(incoming.copy(seq = nextSeq()))
                        PushResult(incoming.type, incoming.key, PushStatus.ACCEPTED)
                    }
                    // The very same version again (a retry after a lost response): nothing to do.
                    incoming.version == existing.version -> PushResult(incoming.type, incoming.key, PushStatus.ACCEPTED)
                    else -> PushResult(incoming.type, incoming.key, PushStatus.SUPERSEDED, winner = existing)
                }
            }
        }
    }

    /** The record currently stored for (type, key), including tombstones. */
    fun record(type: String, key: String): SyncRecord? = lock.withLock {
        connection.query(
            "SELECT type, key, modified_at, device_id, deleted, fields, seq FROM records WHERE type = ? AND key = ?",
            { it.bindText(1, type); it.bindText(2, key) },
            ::readRecord,
        ).firstOrNull()
    }

    // ---- audio hash cache (the hub serves files it did not write itself on a PC host) ----------------

    fun cachedBlobHash(name: String, bytes: Long, mtime: Long): String? = lock.withLock {
        connection.query(
            "SELECT sha256 FROM blob_hashes WHERE name = ? AND bytes = ? AND mtime = ?",
            { it.bindText(1, name); it.bindLong(2, bytes); it.bindLong(3, mtime) },
        ) { it.getText(0) }.firstOrNull()
    }

    fun cacheBlobHash(name: String, bytes: Long, mtime: Long, sha256: String) = lock.withLock {
        connection.exec("INSERT INTO blob_hashes (name, bytes, mtime, sha256) VALUES (?, ?, ?, ?) ON CONFLICT(name) DO UPDATE SET bytes = excluded.bytes, mtime = excluded.mtime, sha256 = excluded.sha256") {
            it.bindText(1, name)
            it.bindLong(2, bytes)
            it.bindLong(3, mtime)
            it.bindText(4, sha256)
        }
        Unit
    }

    fun forgetBlobHash(name: String) = lock.withLock {
        connection.exec("DELETE FROM blob_hashes WHERE name = ?") { it.bindText(1, name) }
        Unit
    }

    private var closed = false

    /** Safe to call twice: a shutdown hook and the normal path may both close the store. */
    override fun close() = lock.withLock {
        if (!closed) {
            closed = true
            connection.close()
        }
    }

    // ---- internals -----------------------------------------------------------------------------------------

    private fun validate(record: SyncRecord) {
        if (record.type !in RecordTypes.ALL) throw InvalidRecordException("Unknown record type")
        if (record.key.isEmpty() || record.key.length > MAX_KEY) throw InvalidRecordException("Invalid record key")
        if (record.modifiedAt < 0) throw InvalidRecordException("Invalid timestamp")
        if (!record.deleted && SyncJson.encodeToString(record.fields).length > MAX_FIELDS_CHARS) {
            throw InvalidRecordException("Record is too large")
        }
    }

    private fun nextSeq(): Long {
        val next = (metaGet(META_SEQ)?.toLongOrNull() ?: 0L) + 1
        metaPut(META_SEQ, next.toString())
        return next
    }

    private fun upsert(record: SyncRecord) {
        connection.exec(
            """
            INSERT INTO records (type, key, modified_at, device_id, deleted, fields, seq) VALUES (?, ?, ?, ?, ?, ?, ?)
            ON CONFLICT(type, key) DO UPDATE SET modified_at = excluded.modified_at, device_id = excluded.device_id,
                deleted = excluded.deleted, fields = excluded.fields, seq = excluded.seq
            """.trimIndent(),
        ) {
            it.bindText(1, record.type)
            it.bindText(2, record.key)
            it.bindLong(3, record.modifiedAt)
            it.bindText(4, record.deviceId)
            it.bindLong(5, if (record.deleted) 1 else 0)
            it.bindText(6, SyncJson.encodeToString(record.fields))
            it.bindLong(7, record.seq)
        }
    }

    private fun readRecord(s: SQLiteStatement) = SyncRecord(
        type = s.getText(0),
        key = s.getText(1),
        modifiedAt = s.getLong(2),
        deviceId = s.getText(3),
        deleted = s.getLong(4) == 1L,
        fields = SyncJson.decodeFromString(JsonObject.serializer(), s.getText(5)),
        seq = s.getLong(6),
    )

    private fun readDevice(s: SQLiteStatement) = DeviceInfo(
        id = s.getText(0),
        name = s.getText(1),
        platform = s.getText(2),
        createdAt = s.getLong(3),
        lastSeenAt = s.getLong(4),
        revokedAt = if (s.isNull(5)) null else s.getLong(5),
    )

    private inline fun <T> transaction(block: () -> T): T {
        connection.execSQL("BEGIN IMMEDIATE")
        try {
            val result = block()
            connection.execSQL("COMMIT")
            return result
        } catch (e: Throwable) {
            runCatching { connection.execSQL("ROLLBACK") }
            throw e
        }
    }

    private fun randomToken(bytes: Int): String =
        Base64.getUrlEncoder().withoutPadding().encodeToString(ByteArray(bytes).also(random::nextBytes))

    companion object {
        const val META_NAME = "cfg.name"
        const val META_PORT = "cfg.port"
        const val META_ADDRESSES = "cfg.addresses"
        private const val META_HUB_ID = "hub_id"
        private const val META_SEQ = "seq"

        private const val DAY_MS = 24L * 60 * 60 * 1000
        private const val LAST_SEEN_RESOLUTION_MS = 60_000L
        private const val MAX_NAME = 64
        const val MIN_ID_PREFIX = 6
        private const val MAX_KEY = 512
        private const val MAX_FIELDS_CHARS = 256 * 1024

        private const val DEVICE_SELECT = "SELECT id, name, platform, created_at, last_seen_at, revoked_at FROM devices"

        private val SCHEMA = listOf(
            "CREATE TABLE IF NOT EXISTS records (type TEXT NOT NULL, key TEXT NOT NULL, modified_at INTEGER NOT NULL, device_id TEXT NOT NULL, deleted INTEGER NOT NULL, fields TEXT NOT NULL, seq INTEGER NOT NULL, PRIMARY KEY (type, key))",
            "CREATE UNIQUE INDEX IF NOT EXISTS records_seq ON records (seq)",
            "CREATE TABLE IF NOT EXISTS devices (id TEXT PRIMARY KEY, name TEXT NOT NULL, platform TEXT NOT NULL, token_hash TEXT NOT NULL UNIQUE, created_at INTEGER NOT NULL, last_seen_at INTEGER NOT NULL, revoked_at INTEGER)",
            "CREATE TABLE IF NOT EXISTS pairing_tokens (hash TEXT PRIMARY KEY, expires_at INTEGER NOT NULL, used_at INTEGER)",
            "CREATE TABLE IF NOT EXISTS meta (k TEXT PRIMARY KEY, v TEXT NOT NULL)",
            "CREATE TABLE IF NOT EXISTS blob_hashes (name TEXT PRIMARY KEY, bytes INTEGER NOT NULL, mtime INTEGER NOT NULL, sha256 TEXT NOT NULL)",
        )

        fun sha256Hex(text: String): String =
            MessageDigest.getInstance("SHA-256").digest(text.toByteArray()).joinToString("") { "%02x".format(it) }
    }
}

private fun SQLiteConnection.exec(sql: String, bind: (SQLiteStatement) -> Unit = {}): Int {
    prepare(sql).use { statement ->
        bind(statement)
        statement.step()
    }
    return prepare("SELECT changes()").use { statement ->
        statement.step()
        statement.getLong(0).toInt()
    }
}

private fun <T> SQLiteConnection.query(sql: String, bind: (SQLiteStatement) -> Unit, read: (SQLiteStatement) -> T): List<T> =
    prepare(sql).use { statement ->
        bind(statement)
        buildList { while (statement.step()) add(read(statement)) }
    }
