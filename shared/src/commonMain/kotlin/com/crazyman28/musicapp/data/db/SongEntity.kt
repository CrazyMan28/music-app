package com.crazyman28.musicapp.data.db

import androidx.room.Entity
import androidx.room.Index
import androidx.room.PrimaryKey

@Entity(
    tableName = "songs",
    indices = [Index(value = ["sourceVideoId"], unique = true)],
)
data class SongEntity(
    @PrimaryKey(autoGenerate = true) val id: Long = 0,
    val title: String,
    val artist: String,
    val sourceVideoId: String,
    val localUri: String,
    val durationMs: Long,
    val addedAt: Long,
    val thumbnailUrl: String? = null,
    val sourceFormat: String,
)
