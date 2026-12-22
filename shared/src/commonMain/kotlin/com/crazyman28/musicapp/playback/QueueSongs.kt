package com.crazyman28.musicapp.playback

import com.crazyman28.musicapp.data.db.SongEntity

/**
 * Finds the songs behind the player's items (media ids are song ids), in the player's order. Songs
 * this process queued itself are [known]; anything else (the playback service filled the player on a
 * headset or car "resume") is looked up in the [library], once per call and only when needed.
 * Items whose song is gone from the library are left out.
 */
class QueueSongs(private val library: suspend () -> List<SongEntity>) {
    suspend fun resolve(mediaIds: List<String>, known: List<SongEntity>): List<SongEntity> {
        var byId = known.associateBy { it.id.toString() }
        if (mediaIds.any { it !in byId }) byId = byId + library().associateBy { it.id.toString() }
        return mediaIds.mapNotNull { byId[it] }
    }
}
