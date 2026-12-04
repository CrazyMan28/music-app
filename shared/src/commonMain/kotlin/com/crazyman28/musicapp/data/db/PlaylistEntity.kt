package com.crazyman28.musicapp.data.db

import androidx.room.Entity
import androidx.room.Index
import androidx.room.PrimaryKey

@Entity(
    tableName = "playlists",
    indices = [Index(value = ["syncId"], unique = true)],
)
data class PlaylistEntity(
    @PrimaryKey(autoGenerate = true) val id: Long = 0,
    val name: String,
    val createdAt: Long,
    /**
     * Identity of this playlist across devices (the local [id] differs on every device). Null until
     * the sync engine first sees the playlist, which fills it in; see [SyncDao.backfillPlaylistSyncIds].
     */
    val syncId: String? = null,
)
