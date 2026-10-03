package com.crazyman28.musicapp.data.db

import androidx.room.Room
import androidx.room.testing.MigrationTestHelper
import androidx.sqlite.SQLiteConnection
import androidx.sqlite.driver.bundled.BundledSQLiteDriver
import androidx.sqlite.execSQL
import java.io.File
import java.nio.file.Files
import java.nio.file.Path
import kotlin.test.Test
import kotlin.test.assertEquals
import kotlin.test.assertNotNull
import kotlin.test.assertNull
import kotlin.test.assertTrue
import kotlinx.coroutines.Dispatchers
import kotlinx.coroutines.runBlocking

/**
 * Runs the real AutoMigrations against the exported schemas, so a user who updates the app keeps
 * their library. Room also validates the migrated database against schemas/.../3.json.
 */
class AppDatabaseMigrationTest {
    private val driver = BundledSQLiteDriver()

    private fun helper(databasePath: Path) = MigrationTestHelper(
        schemaDirectoryPath = Path.of("schemas"),
        databasePath = databasePath,
        driver = driver,
        databaseClass = AppDatabase::class,
        databaseFactory = { AppDatabaseConstructor.initialize() },
    )

    private fun <T> SQLiteConnection.scalar(sql: String, read: (androidx.sqlite.SQLiteStatement) -> T): T =
        prepare(sql).use { check(it.step()); read(it) }

    private fun SQLiteConnection.columns(table: String): List<String> =
        prepare("PRAGMA table_info(`$table`)").use { statement -> buildList { while (statement.step()) add(statement.getText(1)) } }

    private fun SQLiteConnection.tables(): Set<String> =
        prepare("SELECT name FROM sqlite_master WHERE type = 'table'").use { statement ->
            buildSet { while (statement.step()) add(statement.getText(0)) }
        }

    /** A realistic v2 library: a song on a playlist with a label, and a chat. */
    private fun SQLiteConnection.insertV2Library() {
        execSQL("INSERT INTO songs (id, title, artist, sourceVideoId, localUri, durationMs, addedAt, thumbnailUrl, sourceFormat) VALUES (1, 'Song', 'Artist', 'aaaaaaaaaaa', 'file:///a.m4a', 1000, 10, NULL, 'm4a')")
        execSQL("INSERT INTO playlists (id, name, createdAt) VALUES (1, 'Road trip', 20), (2, 'Liked Songs', 21)")
        execSQL("INSERT INTO playlist_song_cross_ref (playlistId, songId, position, addedAt) VALUES (1, 1, 0, 30)")
        execSQL("INSERT INTO labels (id, name, createdAt) VALUES (1, 'Gym', 40)")
        execSQL("INSERT INTO song_labels (songId, labelId, addedAt) VALUES (1, 1, 50)")
        execSQL("INSERT INTO chat_sessions (id, title, createdAt, updatedAt) VALUES (1, 'Chat', 60, 61)")
        execSQL("INSERT INTO chat_messages (id, sessionId, role, content, toolCallsJson, toolCallId, toolName, createdAt) VALUES (1, 1, 'user', 'hi', NULL, NULL, NULL, 62)")
    }

    private fun withDatabasePath(block: (Path) -> Unit) {
        val dir = Files.createTempDirectory("migration-test")
        try {
            block(dir.resolve("migration.db"))
        } finally {
            dir.toFile().deleteRecursively()
        }
    }

    @Test
    fun `migrating from 2 to 3 keeps the library and adds the sync schema`() = withDatabasePath { path ->
        val helper = helper(path)
        helper.createDatabase(2).use { it.insertV2Library() }

        helper.runMigrationsAndValidate(3, emptyList()).use { c ->
            assertEquals("Road trip", c.scalar("SELECT name FROM playlists WHERE id = 1") { it.getText(0) })
            assertEquals("aaaaaaaaaaa", c.scalar("SELECT sourceVideoId FROM songs") { it.getText(0) })
            assertEquals(1L, c.scalar("SELECT COUNT(*) FROM playlist_song_cross_ref") { it.getLong(0) })
            assertEquals(1L, c.scalar("SELECT COUNT(*) FROM song_labels") { it.getLong(0) })
            assertEquals("hi", c.scalar("SELECT content FROM chat_messages") { it.getText(0) })

            assertTrue("syncId" in c.columns("playlists"))
            assertTrue("syncId" in c.columns("chat_sessions"))
            assertTrue("syncId" in c.columns("chat_messages"))
            assertEquals(
                0L,
                c.scalar("SELECT COUNT(*) FROM playlists WHERE syncId IS NOT NULL") { it.getLong(0) },
                "ids are filled in lazily by the sync engine, not by the migration",
            )
            assertTrue(c.tables().containsAll(setOf("sync_state", "sync_meta", "sync_blob")))
        }
    }

    @Test
    fun `migrating all the way from 1 to 3 also works`() = withDatabasePath { path ->
        val helper = helper(path)
        helper.createDatabase(1).use { c ->
            c.execSQL("INSERT INTO songs (id, title, artist, sourceVideoId, localUri, durationMs, addedAt, thumbnailUrl, sourceFormat) VALUES (1, 'Old', 'Artist', 'aaaaaaaaaaa', 'file:///a.m4a', 1000, 10, NULL, 'm4a')")
            c.execSQL("INSERT INTO playlists (id, name, createdAt) VALUES (1, 'Old playlist', 20)")
        }

        helper.runMigrationsAndValidate(3, emptyList()).use { c ->
            assertEquals("Old", c.scalar("SELECT title FROM songs") { it.getText(0) })
            assertEquals("Old playlist", c.scalar("SELECT name FROM playlists") { it.getText(0) })
            assertTrue(c.tables().containsAll(setOf("labels", "chat_sessions", "sync_state")))
        }
    }

    @Test
    fun `after migrating, the app can fill in sync ids and use the new tables`() = withDatabasePath { path ->
        val helper = helper(path)
        helper.createDatabase(2).use { it.insertV2Library() }
        helper.runMigrationsAndValidate(3, emptyList()).close()

        val db = Room.databaseBuilder<AppDatabase>(name = path.toAbsolutePath().toString())
            .setDriver(driver)
            .setQueryCoroutineContext(Dispatchers.IO)
            .build()
        try {
            runBlocking {
                val sync = db.syncDao()
                assertEquals(2, sync.backfillPlaylistSyncIds())
                assertEquals(1, sync.backfillChatSessionSyncIds())
                assertEquals(1, sync.backfillChatMessageSyncIds())

                val playlists = db.playlistDao().getAllOnce()
                assertEquals(2, playlists.map { it.syncId }.toSet().size)
                assertTrue(playlists.all { it.syncId != null })
                assertNull(sync.state("song", "aaaaaaaaaaa"))
                assertNotNull(db.songDao().findBySourceVideoId("aaaaaaaaaaa"))
            }
        } finally {
            db.close()
        }
    }
}
