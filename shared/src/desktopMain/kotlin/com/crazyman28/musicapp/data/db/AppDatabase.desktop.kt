package com.crazyman28.musicapp.data.db

import androidx.room.Room
import androidx.room.RoomDatabase
import com.crazyman28.musicapp.util.AppPaths

fun createDatabaseBuilder(): RoomDatabase.Builder<AppDatabase> {
    val paths = AppPaths.default
    paths.createDataDir()
    // Must run before Room opens the file: see DatabaseFileGuard.
    DatabaseFileGuard.backupIfNewer(paths.dbFile, AppDatabaseInfo.SCHEMA_VERSION)
    return Room.databaseBuilder(name = paths.dbFile.absolutePath)
}

fun buildAppDatabase(): AppDatabase =
    createDatabaseBuilder()
        .setDriver(androidx.sqlite.driver.bundled.BundledSQLiteDriver())
        .setQueryCoroutineContext(kotlinx.coroutines.Dispatchers.IO.limitedParallelism(1))
        .fallbackToDestructiveMigrationOnDowngrade(dropAllTables = true)
        .build()
