package com.crazyman28.musicapp.data.db

import androidx.sqlite.SQLiteConnection
import androidx.sqlite.driver.bundled.BundledSQLiteDriver
import androidx.sqlite.execSQL
import java.io.File
import java.nio.file.Files
import kotlin.test.Test
import kotlin.test.assertEquals
import kotlin.test.assertFalse
import kotlin.test.assertNotNull
import kotlin.test.assertNull
import kotlin.test.assertTrue

class DatabaseFileGuardTest {
    private val driver = BundledSQLiteDriver()

    private fun withDir(block: (File) -> Unit) {
        val dir = Files.createTempDirectory("db-guard").toFile()
        try {
            block(dir)
        } finally {
            dir.deleteRecursively()
        }
    }

    private fun open(file: File, version: Int, wal: Boolean = false, rows: List<String> = emptyList()): SQLiteConnection {
        val connection = driver.open(file.absolutePath)
        if (wal) connection.execSQL("PRAGMA journal_mode=WAL")
        connection.execSQL("CREATE TABLE IF NOT EXISTS t (x TEXT)")
        rows.forEach { connection.execSQL("INSERT INTO t VALUES ('$it')") }
        connection.execSQL("PRAGMA user_version = $version")
        return connection
    }

    private fun readRows(file: File): List<String> {
        val connection = driver.open(file.absolutePath)
        try {
            return connection.prepare("SELECT x FROM t ORDER BY rowid").use { statement ->
                buildList { while (statement.step()) add(statement.getText(0)) }
            }
        } finally {
            connection.close()
        }
    }

    @Test
    fun `a database from a newer version is copied aside before Room can wipe it`() = withDir { dir ->
        val db = File(dir, "music-app.db")
        open(db, version = 7, rows = listOf("precious")).close()

        val backup = DatabaseFileGuard.backupIfNewer(db, supportedVersion = 3)

        assertNotNull(backup)
        assertEquals("music-app.db.bak-v7", backup.name)
        assertEquals(listOf("precious"), readRows(backup))
        assertTrue(db.isFile, "the original must be left for Room to deal with")
    }

    @Test
    fun `data still in the write ahead log is included in the backup`() = withDir { dir ->
        val db = File(dir, "music-app.db")
        // Keep this connection open so the rows stay in the -wal file, as they do while an app runs.
        val writer = open(db, version = 9, wal = true, rows = listOf("in-the-wal"))
        try {
            val backup = DatabaseFileGuard.backupIfNewer(db, supportedVersion = 3)

            assertNotNull(backup)
            assertEquals(listOf("in-the-wal"), readRows(backup))
        } finally {
            writer.close()
        }
    }

    @Test
    fun `nothing is copied when the database is current or older`() = withDir { dir ->
        val db = File(dir, "music-app.db")

        open(db, version = 3).close()
        assertNull(DatabaseFileGuard.backupIfNewer(db, supportedVersion = 3))

        open(db, version = 2).close()
        assertNull(DatabaseFileGuard.backupIfNewer(db, supportedVersion = 3))

        assertEquals(listOf("music-app.db"), dir.list()!!.filter { it.startsWith("music-app.db") }.sorted())
    }

    @Test
    fun `a missing or unreadable file is left alone without an error`() = withDir { dir ->
        assertNull(DatabaseFileGuard.backupIfNewer(File(dir, "absent.db"), supportedVersion = 3))

        val garbage = File(dir, "garbage.db").apply { writeBytes(ByteArray(2048) { 0x7F }) }
        assertNull(DatabaseFileGuard.backupIfNewer(garbage, supportedVersion = 3))
        assertFalse(File(dir, "garbage.db.bak-v0").exists())
    }

    @Test
    fun `the first backup of newer data is never overwritten`() = withDir { dir ->
        val db = File(dir, "music-app.db")
        open(db, version = 7, rows = listOf("first")).close()
        val first = DatabaseFileGuard.backupIfNewer(db, supportedVersion = 3)

        driver.open(db.absolutePath).also { it.execSQL("INSERT INTO t VALUES ('second')") }.close()
        val second = DatabaseFileGuard.backupIfNewer(db, supportedVersion = 3)

        assertEquals(first, second)
        assertEquals(listOf("first"), readRows(second!!))
    }
}
