package com.crazyman28.musicapp.data.db

import android.content.Context
import androidx.room.Room
import androidx.room.RoomDatabase
import androidx.sqlite.driver.bundled.BundledSQLiteDriver
import kotlinx.coroutines.Dispatchers

fun createDatabaseBuilder(context: Context): RoomDatabase.Builder<AppDatabase> {
    val appContext = context.applicationContext
    val dbFile = appContext.getDatabasePath("music-app.db")
    // Must run before Room opens the file: see DatabaseFileGuard.
    DatabaseFileGuard.backupIfNewer(dbFile, AppDatabaseInfo.SCHEMA_VERSION)
    return Room.databaseBuilder(context = appContext, name = dbFile.absolutePath)
}

/**
 * Single process-wide DB for UI and WorkManager workers (same Koin singleton).
 *
 * v1→v2 AutoMigration only adds chat/label tables and v2→v3 only adds syncId columns and the
 * sync_* tables; [songs] is unchanged. A migration failure
 * would throw on first open and break Search library queries too — not a worker-only path.
 * [BundledSQLiteDriver] uses a small connection pool; unbounded [Dispatchers.IO] can time out
 * acquiring a connection when Search is observing songs while [DownloadWorker] inserts, so
 * queries are serialized on a single IO lane.
 */
fun buildAppDatabase(context: Context): AppDatabase =
    createDatabaseBuilder(context)
        .setDriver(BundledSQLiteDriver())
        .setQueryCoroutineContext(Dispatchers.IO.limitedParallelism(1))
        .fallbackToDestructiveMigrationOnDowngrade(dropAllTables = true)
        .build()
