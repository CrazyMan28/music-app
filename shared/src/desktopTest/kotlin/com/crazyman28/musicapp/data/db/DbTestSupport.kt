package com.crazyman28.musicapp.data.db

import androidx.room.Room
import androidx.sqlite.driver.bundled.BundledSQLiteDriver
import java.io.File
import java.nio.file.Files
import kotlinx.coroutines.Dispatchers

/** A real Room database on a temp file, so tests exercise the same SQLite and queries as the app. */
internal class TestDatabase : AutoCloseable {
    val directory: File = Files.createTempDirectory("music-app-db-test").toFile()
    val file: File = File(directory, "test.db")
    val db: AppDatabase = open()

    private fun open(): AppDatabase = Room.databaseBuilder<AppDatabase>(name = file.absolutePath)
        .setDriver(BundledSQLiteDriver())
        .setQueryCoroutineContext(Dispatchers.IO)
        .build()

    override fun close() {
        db.close()
        directory.deleteRecursively()
    }
}

internal fun song(videoId: String, addedAt: Long = 1L, title: String = "Song $videoId") = SongEntity(
    title = title,
    artist = "Artist",
    sourceVideoId = videoId,
    localUri = "file:///music/$videoId.m4a",
    durationMs = 180_000,
    addedAt = addedAt,
    sourceFormat = "m4a",
)
