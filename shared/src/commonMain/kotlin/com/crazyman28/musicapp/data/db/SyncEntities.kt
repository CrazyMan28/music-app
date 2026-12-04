package com.crazyman28.musicapp.data.db

import androidx.room.Entity
import androidx.room.Index
import androidx.room.PrimaryKey

/**
 * What the sync engine knows about one synced record: which version this device last agreed on
 * with the hub, and whether there is a local change still to send. The synced tables themselves
 * (songs, playlists, ...) have no timestamps or tombstones; change detection compares them against
 * this table instead.
 */
@Entity(
    tableName = "sync_state",
    primaryKeys = ["recordType", "recordKey"],
    indices = [Index(value = ["dirty"]), Index(value = ["applied"])],
)
data class SyncStateEntity(
    val recordType: String,
    val recordKey: String,
    val modifiedAt: Long,
    val deviceId: String,
    /** A tombstone: the record was deleted. */
    val deleted: Boolean,
    /** A local change the hub has not accepted yet. */
    val dirty: Boolean,
    /**
     * The record's data is in the local tables. False while it waits for something it depends on,
     * such as a playlist entry whose song's audio has not arrived yet.
     */
    val applied: Boolean,
    /** Hash of the local row's synced fields when it was last reconciled; a different hash is a local edit. */
    val fingerprint: String,
    /**
     * The record's fields (as JSON), kept only while [applied] is false so the engine can retry
     * without asking the hub again. Null once the record has been applied.
     */
    val pendingPayload: String? = null,
)

/** Small key/value facts about this device's sync: the database epoch, the clock floor, the hub it was seeded for. */
@Entity(tableName = "sync_meta")
data class SyncMetaEntity(
    @PrimaryKey val metaKey: String,
    val metaValue: String,
)

/** Hash cache for audio files, so a large file is hashed once rather than on every sync. */
@Entity(tableName = "sync_blob")
data class SyncBlobEntity(
    @PrimaryKey val videoId: String,
    val ext: String,
    val bytes: Long,
    /** The file's modification time when it was hashed; a different value means the hash is stale. */
    val lastModified: Long,
    val sha256: String,
    /** The hub is known to have this file. */
    val onHub: Boolean,
)
