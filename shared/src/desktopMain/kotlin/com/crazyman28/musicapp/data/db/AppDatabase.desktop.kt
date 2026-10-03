package com.crazyman28.musicapp.data.db

import androidx.room.Room
import androidx.room.RoomDatabase
import com.crazyman28.musicapp.util.AppPaths

fun createDatabaseBuilder(): RoomDatabase.Builder<AppDatabase> {
    val paths = AppPaths.default
    paths.createDataDir()
    return Room.databaseBuilder(name = paths.dbFile.absolutePath)
}

fun buildAppDatabase(): AppDatabase =
    createDatabaseBuilder()
        .setDriver(androidx.sqlite.driver.bundled.BundledSQLiteDriver())
        .setQueryCoroutineContext(kotlinx.coroutines.Dispatchers.IO.limitedParallelism(1))
        .fallbackToDestructiveMigrationOnDowngrade(dropAllTables = true)
        .build()
