package com.crazyman28.musicapp.data.db

import androidx.room.Room
import androidx.room.RoomDatabase
import java.io.File

fun createDatabaseBuilder(): RoomDatabase.Builder<AppDatabase> {
    val appDataDir = File(System.getProperty("user.home"), "AppData/Local/MusicApp").apply { mkdirs() }
    val dbFile = File(appDataDir, "music-app.db")
    return Room.databaseBuilder(name = dbFile.absolutePath)
}

fun buildAppDatabase(): AppDatabase =
    createDatabaseBuilder()
        .setDriver(androidx.sqlite.driver.bundled.BundledSQLiteDriver())
        .setQueryCoroutineContext(kotlinx.coroutines.Dispatchers.IO.limitedParallelism(1))
        .fallbackToDestructiveMigrationOnDowngrade(dropAllTables = true)
        .build()
