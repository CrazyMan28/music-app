package com.crazyman28.musicapp.data.db

import kotlin.test.Test
import kotlin.test.assertEquals
import kotlin.test.assertFailsWith
import kotlin.test.assertNotEquals
import kotlin.test.assertNull
import kotlin.test.assertTrue
import kotlinx.coroutines.flow.first
import kotlinx.coroutines.runBlocking

class SyncDaoTest {
    private fun state(
        key: String,
        type: String = "song",
        modifiedAt: Long = 1,
        deleted: Boolean = false,
        dirty: Boolean = false,
        applied: Boolean = true,
        fingerprint: String = "fp",
    ) = SyncStateEntity(type, key, modifiedAt, "device", deleted, dirty, applied, fingerprint)

    @Test
    fun `sync state is upserted by type and key`() = runBlocking<Unit> {
        TestDatabase().use { t ->
            val dao = t.db.syncDao()

            dao.upsertStates(listOf(state("a", fingerprint = "one"), state("a", type = "playlist", fingerprint = "other")))
            dao.upsertStates(listOf(state("a", fingerprint = "two")))

            assertEquals("two", dao.state("song", "a")?.fingerprint)
            assertEquals("other", dao.state("playlist", "a")?.fingerprint)
            assertEquals(1, dao.statesOfType("song").size)
            assertNull(dao.state("song", "missing"))
        }
    }

    @Test
    fun `dirty states come oldest first and respect the limit`() = runBlocking<Unit> {
        TestDatabase().use { t ->
            val dao = t.db.syncDao()
            dao.upsertStates(
                listOf(
                    state("new", modifiedAt = 30, dirty = true),
                    state("old", modifiedAt = 10, dirty = true),
                    state("mid", modifiedAt = 20, dirty = true),
                    state("clean", modifiedAt = 5, dirty = false),
                ),
            )

            assertEquals(listOf("old", "mid", "new"), dao.dirtyStates(10).map { it.recordKey })
            assertEquals(listOf("old", "mid"), dao.dirtyStates(2).map { it.recordKey })
        }
    }

    @Test
    fun `records waiting on a dependency are listed as unapplied`() = runBlocking<Unit> {
        TestDatabase().use { t ->
            val dao = t.db.syncDao()
            dao.upsertStates(
                listOf(
                    state("waiting", applied = false),
                    state("done", applied = true),
                    state("gone", applied = false, deleted = true),
                ),
            )

            assertEquals(setOf("waiting", "gone"), dao.unappliedStates().map { it.recordKey }.toSet())
            // A tombstone that never applied is not something the user is waiting for.
            assertEquals(1, dao.observeUnappliedCount().first())
        }
    }

    @Test
    fun `the dirty count follows changes`() = runBlocking<Unit> {
        TestDatabase().use { t ->
            val dao = t.db.syncDao()
            assertEquals(0, dao.observeDirtyCount().first())

            dao.upsertStates(listOf(state("a", dirty = true), state("b", dirty = true), state("c", dirty = false)))
            assertEquals(2, dao.observeDirtyCount().first())

            dao.upsertStates(listOf(state("a", dirty = false)))
            assertEquals(1, dao.observeDirtyCount().first())
        }
    }

    @Test
    fun `only old, fully synced tombstones are purged`() = runBlocking<Unit> {
        TestDatabase().use { t ->
            val dao = t.db.syncDao()
            dao.upsertStates(
                listOf(
                    state("old-tombstone", modifiedAt = 10, deleted = true),
                    state("old-unsent-tombstone", modifiedAt = 10, deleted = true, dirty = true),
                    state("recent-tombstone", modifiedAt = 100, deleted = true),
                    state("old-live", modifiedAt = 10),
                ),
            )

            assertEquals(1, dao.purgeTombstonesOlderThan(50))

            assertEquals(
                setOf("old-unsent-tombstone", "recent-tombstone", "old-live"),
                dao.statesOfType("song").map { it.recordKey }.toSet(),
            )
        }
    }

    @Test
    fun `states can be deleted one at a time or all at once`() = runBlocking<Unit> {
        TestDatabase().use { t ->
            val dao = t.db.syncDao()
            dao.upsertStates(listOf(state("a"), state("b")))

            dao.deleteState("song", "a")
            assertEquals(listOf("b"), dao.statesOfType("song").map { it.recordKey })

            dao.clearStates()
            assertTrue(dao.statesOfType("song").isEmpty())
        }
    }

    @Test
    fun `meta values are stored, replaced and removed`() = runBlocking<Unit> {
        TestDatabase().use { t ->
            val dao = t.db.syncDao()
            assertNull(dao.meta("dbEpoch"))

            dao.putMeta(SyncMetaEntry("dbEpoch", "one"))
            dao.putMeta(SyncMetaEntry("dbEpoch", "two"))
            assertEquals("two", dao.meta("dbEpoch"))

            dao.deleteMeta("dbEpoch")
            assertNull(dao.meta("dbEpoch"))
        }
    }

    @Test
    fun `the audio hash cache remembers whether the hub has the file`() = runBlocking<Unit> {
        TestDatabase().use { t ->
            val dao = t.db.syncDao()
            dao.upsertBlob(SyncBlobEntity("aaaaaaaaaaa", "m4a", 100, 5, "h".repeat(64), onHub = true))
            dao.upsertBlob(SyncBlobEntity("bbbbbbbbbbb", "m4a", 200, 6, "i".repeat(64), onHub = true))

            dao.markAllBlobsNotOnHub()

            assertEquals(false, dao.blob("aaaaaaaaaaa")?.onHub)
            assertEquals(200L, dao.blob("bbbbbbbbbbb")?.bytes)
            dao.deleteBlob("aaaaaaaaaaa")
            assertNull(dao.blob("aaaaaaaaaaa"))
        }
    }

    @Test
    fun `whole table reads return every synced row`() = runBlocking<Unit> {
        TestDatabase().use { t ->
            val db = t.db
            val songId = db.songDao().insert(song("aaaaaaaaaaa"))
            val playlistId = db.playlistDao().insert(PlaylistEntity(name = "Mix", createdAt = 1))
            db.playlistSongCrossRefDao().addSongToPlaylist(PlaylistSongCrossRef(playlistId, songId, 0, 5))
            val labelId = db.labelDao().insert(LabelEntity(name = "Gym", createdAt = 1))
            db.labelDao().addSongLabel(SongLabelCrossRef(songId, labelId, 6))
            val sessionId = db.chatSessionDao().insert(ChatSessionEntity(title = "Chat", createdAt = 1, updatedAt = 2))
            db.chatMessageDao().insert(ChatMessageEntity(sessionId = sessionId, role = "user", content = "hi", createdAt = 3))

            val sync = db.syncDao()
            assertEquals(listOf(PlaylistSongCrossRef(playlistId, songId, 0, 5)), sync.allPlaylistItems())
            assertEquals(listOf(SongLabelCrossRef(songId, labelId, 6)), sync.allSongLabels())
            assertEquals("Chat", sync.allChatSessions().single().title)
            assertEquals("hi", sync.allChatMessages().single().content)
        }
    }

    @Test
    fun `new rows have no sync id until the backfill gives each a distinct one`() = runBlocking<Unit> {
        TestDatabase().use { t ->
            val db = t.db
            repeat(3) { db.playlistDao().insert(PlaylistEntity(name = "P$it", createdAt = it.toLong())) }
            val sessionId = db.chatSessionDao().insert(ChatSessionEntity(title = "S", createdAt = 1, updatedAt = 1))
            repeat(2) { db.chatMessageDao().insert(ChatMessageEntity(sessionId = sessionId, role = "user", content = "m$it", createdAt = it.toLong())) }
            assertTrue(db.playlistDao().getAllOnce().all { it.syncId == null })

            val sync = db.syncDao()
            assertEquals(3, sync.backfillPlaylistSyncIds())
            assertEquals(1, sync.backfillChatSessionSyncIds())
            assertEquals(2, sync.backfillChatMessageSyncIds())

            val ids = db.playlistDao().getAllOnce().map { it.syncId }
            assertTrue(ids.all { it != null && Regex("[0-9a-f]{32}").matches(it) }, "$ids")
            assertEquals(3, ids.toSet().size, "every playlist needs its own id")
            assertEquals(2, sync.allChatMessages().map { it.syncId }.toSet().size)
        }
    }

    @Test
    fun `the backfill is repeatable and never changes an id that exists`() = runBlocking<Unit> {
        TestDatabase().use { t ->
            val db = t.db
            db.playlistDao().insert(PlaylistEntity(name = "Keep", createdAt = 1, syncId = "fixed-id"))
            db.playlistDao().insert(PlaylistEntity(name = "Fill", createdAt = 2))
            val sync = db.syncDao()

            assertEquals(1, sync.backfillPlaylistSyncIds())
            val first = db.playlistDao().getAllOnce().associate { it.name to it.syncId }
            assertEquals(0, sync.backfillPlaylistSyncIds())

            assertEquals("fixed-id", first["Keep"])
            assertNotEquals(null, first["Fill"])
            assertEquals(first, db.playlistDao().getAllOnce().associate { it.name to it.syncId })
        }
    }

    @Test
    fun `two playlists cannot share a sync id`() = runBlocking<Unit> {
        TestDatabase().use { t ->
            t.db.playlistDao().insert(PlaylistEntity(name = "A", createdAt = 1, syncId = "same"))

            assertFailsWith<Exception> {
                t.db.playlistDao().insert(PlaylistEntity(name = "B", createdAt = 2, syncId = "same"))
            }
        }
    }
}

private fun SyncMetaEntry(key: String, value: String) = SyncMetaEntity(key, value)
