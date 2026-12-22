package com.crazyman28.musicapp.playback

import com.crazyman28.musicapp.data.db.SongEntity
import com.crazyman28.musicapp.data.settings.KeyValueStore

/** Where playback was: the queue (song ids, in play order), the current song in it, and how far in. */
data class ResumePoint(val songIds: List<Long>, val index: Int, val positionMs: Long) {
    /**
     * The queue rebuilt from the library as it is now, or null when none of it is left. Songs deleted
     * since are skipped; if the current one is gone, the next surviving song starts from the top.
     */
    fun restore(library: List<SongEntity>): RestoredQueue? {
        val byId = library.associateBy { it.id }
        val current = songIds.getOrNull(index)
        val songs = songIds.mapNotNull { byId[it] }
        if (songs.isEmpty()) return null
        val kept = songs.indexOfFirst { it.id == current }
        if (kept >= 0) return RestoredQueue(songs, kept, positionMs.coerceAtLeast(0L))
        // The current song was deleted: continue with the first survivor after it (or the last one).
        val after = songIds.drop(index + 1).firstNotNullOfOrNull { id -> songs.indexOfFirst { it.id == id }.takeIf { it >= 0 } }
        return RestoredQueue(songs, after ?: songs.lastIndex, 0L)
    }
}

data class RestoredQueue(val songs: List<SongEntity>, val index: Int, val positionMs: Long)

/** Keeps the [ResumePoint] in the app's preferences, so it survives the process being killed. */
class PlaybackResumeStore(private val store: KeyValueStore) {
    /** [point] null forgets it (the user stopped playback). */
    fun save(point: ResumePoint?) {
        if (point == null || point.songIds.isEmpty()) {
            store.putString(KEY_QUEUE, null)
            return
        }
        store.putString(KEY_QUEUE, point.songIds.joinToString(","))
        store.putLong(KEY_INDEX, point.index.toLong())
        store.putLong(KEY_POSITION, point.positionMs.coerceAtLeast(0L))
    }

    fun load(): ResumePoint? {
        val raw = store.getString(KEY_QUEUE, null)?.takeIf { it.isNotBlank() } ?: return null
        val ids = raw.split(',').map { it.trim().toLongOrNull() ?: return null }
        val index = store.getLong(KEY_INDEX, 0L).toInt().coerceIn(0, ids.lastIndex)
        return ResumePoint(ids, index, store.getLong(KEY_POSITION, 0L).coerceAtLeast(0L))
    }

    private companion object {
        const val KEY_QUEUE = "playback.resume.queue"
        const val KEY_INDEX = "playback.resume.index"
        const val KEY_POSITION = "playback.resume.position"
    }
}

/** Decides when to write the [ResumePoint] as the player's state changes. */
class ResumeTracker(private val store: PlaybackResumeStore, private val saveEveryMs: Long = 10_000L) {
    private var saved: ResumePoint? = null
    private var savedPlaying = false

    /**
     * Saves when the queue or the current song changes, on pause, and every [saveEveryMs] of playback
     * (so a killed app loses at most that much). An empty player saves nothing: at launch it is empty
     * until the saved queue is put back, and only [stopped] means "forget it".
     */
    fun onState(state: PlaybackUiState) {
        val songId = state.songId ?: return
        if (state.queue.isEmpty()) return
        val ids = state.queue.map { it.id }
        val index = ids.indexOf(songId).takeIf { it >= 0 } ?: state.currentIndex.coerceIn(0, ids.lastIndex)
        val point = ResumePoint(ids, index, state.positionMs.coerceAtLeast(0L))
        val last = saved
        val due = last == null ||
            last.songIds != point.songIds ||
            last.index != point.index ||
            (savedPlaying && !state.isPlaying) ||
            (!state.isPlaying && point.positionMs != last.positionMs) || // a seek while paused
            kotlin.math.abs(point.positionMs - last.positionMs) >= saveEveryMs
        savedPlaying = state.isPlaying
        if (!due) return
        store.save(point)
        saved = point
    }

    /** The user stopped playback: there is nothing to come back to. */
    fun stopped() {
        saved = null
        savedPlaying = false
        store.save(null)
    }
}
