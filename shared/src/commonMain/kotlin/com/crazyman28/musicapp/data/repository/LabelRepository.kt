package com.crazyman28.musicapp.data.repository

import com.crazyman28.musicapp.data.db.LabelDao
import com.crazyman28.musicapp.data.db.LabelEntity
import com.crazyman28.musicapp.data.db.SongDao
import com.crazyman28.musicapp.data.db.SongEntity
import com.crazyman28.musicapp.data.db.SongLabelCrossRef
import com.crazyman28.musicapp.util.currentTimeMillis
import kotlinx.coroutines.flow.Flow

class LabelRepository(
    private val labelDao: LabelDao,
    private val songDao: SongDao,
) {
    fun observeLabels(): Flow<List<LabelEntity>> = labelDao.observeAll()

    suspend fun allLabels(): List<LabelEntity> = labelDao.getAll()

    suspend fun findOrCreate(name: String): LabelEntity {
        val trimmed = name.trim()
        require(trimmed.isNotEmpty()) { "Label name cannot be blank." }
        labelDao.findByName(trimmed)?.let { return it }
        val id = labelDao.insert(LabelEntity(name = trimmed, createdAt = currentTimeMillis()))
        return labelDao.findById(id) ?: LabelEntity(id = id, name = trimmed, createdAt = currentTimeMillis())
    }

    suspend fun deleteLabel(id: Long) = labelDao.delete(id)

    suspend fun labelsForSong(songId: Long): List<LabelEntity> = labelDao.labelsForSong(songId)

    suspend fun addLabelToSong(songId: Long, labelName: String): LabelEntity {
        songDao.getById(songId) ?: error("Song $songId not found.")
        val label = findOrCreate(labelName)
        if (!labelDao.isLabeled(songId, label.id)) {
            labelDao.addSongLabel(
                SongLabelCrossRef(
                    songId = songId,
                    labelId = label.id,
                    addedAt = currentTimeMillis(),
                ),
            )
        }
        return label
    }

    suspend fun removeLabelFromSong(songId: Long, labelName: String): Boolean {
        val label = labelDao.findByName(labelName.trim()) ?: return false
        labelDao.removeSongLabel(songId, label.id)
        return true
    }

    suspend fun songsWithLabel(labelName: String): List<SongEntity> {
        val label = labelDao.findByName(labelName.trim()) ?: return emptyList()
        return labelDao.songIdsForLabel(label.id).mapNotNull { songDao.getById(it) }
    }
}
