package com.crazyman28.musicapp.data.db

import androidx.sqlite.SQLiteConnection
import androidx.sqlite.SQLiteDriver
import androidx.sqlite.driver.bundled.BundledSQLiteDriver
import androidx.sqlite.execSQL
import java.io.File

/**
 * The database is opened with `fallbackToDestructiveMigrationOnDowngrade`, which wipes every table
 * when the file on disk was written by a *newer* app version (for example after installing an older
 * build over a newer one). Before sync that only lost local data the user could rebuild; with sync a
 * silent wipe is worse, so before Room can open the file a database from the future is copied aside.
 */
object DatabaseFileGuard {
    /**
     * Copies [dbFile] to `<name>.bak-v<N>` when its schema version N is newer than
     * [supportedVersion]. Returns the backup (also when it already existed, which is never
     * overwritten so the first copy of the newer data survives repeated launches), or null when
     * nothing needed saving or the file is missing or unreadable (Room then deals with it as before).
     */
    fun backupIfNewer(
        dbFile: File,
        supportedVersion: Int,
        driver: SQLiteDriver = BundledSQLiteDriver(),
    ): File? {
        if (!dbFile.isFile) return null
        val onDisk = try {
            withConnection(dbFile, driver) { connection ->
                val version = connection.prepare("PRAGMA user_version").use { statement ->
                    if (statement.step()) statement.getLong(0).toInt() else 0
                }
                if (version > supportedVersion) {
                    // Fold the write-ahead log into the main file so the copy below holds everything.
                    connection.execSQL("PRAGMA wal_checkpoint(TRUNCATE)")
                }
                version
            }
        } catch (e: Exception) {
            return null
        }
        if (onDisk <= supportedVersion) return null

        val backup = File(dbFile.parentFile, "${dbFile.name}.bak-v$onDisk")
        if (!backup.exists()) dbFile.copyTo(backup)
        return backup
    }

    private inline fun <T> withConnection(dbFile: File, driver: SQLiteDriver, block: (SQLiteConnection) -> T): T {
        val connection = driver.open(dbFile.absolutePath)
        try {
            return block(connection)
        } finally {
            connection.close()
        }
    }
}
