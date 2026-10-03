package com.crazyman28.musicapp.data.db

import androidx.room.AutoMigration
import androidx.room.Database
import androidx.room.RoomDatabase

@androidx.room.ConstructedBy(AppDatabaseConstructor::class)
@Database(
    entities = [
        SongEntity::class,
        PlaylistEntity::class,
        PlaylistSongCrossRef::class,
        ChatSessionEntity::class,
        ChatMessageEntity::class,
        LabelEntity::class,
        SongLabelCrossRef::class,
        SyncStateEntity::class,
        SyncMetaEntity::class,
        SyncBlobEntity::class,
    ],
    version = AppDatabaseInfo.SCHEMA_VERSION,
    exportSchema = true,
    autoMigrations = [
        AutoMigration(from = 1, to = 2),
        // Adds nullable syncId columns (+ unique indexes) and the sync_* tables. Existing rows get
        // their syncId lazily from SyncDao.backfill*SyncIds, so no migration spec is needed.
        AutoMigration(from = 2, to = 3),
    ],
)
abstract class AppDatabase : RoomDatabase() {
    abstract fun songDao(): SongDao
    abstract fun playlistDao(): PlaylistDao
    abstract fun playlistSongCrossRefDao(): PlaylistSongCrossRefDao
    abstract fun chatSessionDao(): ChatSessionDao
    abstract fun chatMessageDao(): ChatMessageDao
    abstract fun labelDao(): LabelDao
    abstract fun syncDao(): SyncDao
}

object AppDatabaseInfo {
    /** Keep in step with the newest file in shared/schemas (a test enforces it). */
    const val SCHEMA_VERSION = 3
}

@Suppress("KotlinNoActualForExpect")
expect object AppDatabaseConstructor : androidx.room.RoomDatabaseConstructor<AppDatabase> {
    override fun initialize(): AppDatabase
}
