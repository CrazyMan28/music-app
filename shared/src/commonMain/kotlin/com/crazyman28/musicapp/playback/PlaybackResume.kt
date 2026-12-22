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

/**
 * Keeps the [ResumePoint] in the app's preferences, so it survives the process being killed. The
 * whole point is one value ("index|position|id,id,..."), written in one go: a kill can never leave
 * a new queue with an old index. (SharedPreferences rewrites its whole file on every write anyway, so
 * splitting the queue off into its own key would save no I/O.)
 */
class PlaybackResumeStore(private val store: KeyValueStore) {
    /** The last queue written and its text, so a position-only save doesn't rebuild it. */
    private var lastIds: List<Long>? = null
    private var lastIdsText = ""

    /** [point] null forgets it (the user stopped playback). */
    fun save(point: ResumePoint?) {
        if (point == null || point.songIds.isEmpty()) {
            store.putString(KEY_POINT, null)
            if (store.getString(LEGACY_QUEUE, null) != null) store.putString(LEGACY_QUEUE, null)
            return
        }
        if (point.songIds != lastIds) {
            lastIds = point.songIds
            lastIdsText = point.songIds.joinToString(",")
        }
        store.putString(KEY_POINT, "${point.index}|${point.positionMs.coerceAtLeast(0L)}|$lastIdsText")
    }

    fun load(): ResumePoint? {
        val raw = store.getString(KEY_POINT, null)
        if (raw == null) return loadLegacy()
        val parts = raw.split('|', limit = 3)
        if (parts.size != 3) return null
        val index = parts[0].toIntOrNull() ?: return null
        val position = parts[1].toLongOrNull() ?: return null
        val ids = parseIds(parts[2]) ?: return null
        return ResumePoint(ids, index.coerceIn(0, ids.lastIndex), position.coerceAtLeast(0L))
    }

    /** The three separate keys the first version wrote. */
    private fun loadLegacy(): ResumePoint? {
        val ids = parseIds(store.getString(LEGACY_QUEUE, null) ?: return null) ?: return null
        val index = store.getLong(LEGACY_INDEX, 0L).toInt().coerceIn(0, ids.lastIndex)
        return ResumePoint(ids, index, store.getLong(LEGACY_POSITION, 0L).coerceAtLeast(0L))
    }

    private fun parseIds(text: String): List<Long>? {
        if (text.isBlank()) return null
        return text.split(',').map { it.trim().toLongOrNull() ?: return null }
    }

    private companion object {
        const val KEY_POINT = "playback.resume.point"
        const val LEGACY_QUEUE = "playback.resume.queue"
        const val LEGACY_INDEX = "playback.resume.index"
        const val LEGACY_POSITION = "playback.resume.position"
    }
}

/** Decides when to write the [ResumePoint] as the player's state changes. */
class ResumeTracker(private val store: PlaybackResumeStore, private val saveEveryMs: Long = 10_000L) {
    private var saved: ResumePoint? = null
    private var savedPlaying = false

    /**
     * Saves when the queue or the current song changes, on pause, and every [saveEveryMs] of playback
     * (so a killed app loses at most that much). A player that is empty from the start saves nothing
     * (at launch it is empty until the saved queue is put back); one emptied later forgets the point.
     */
    fun onState(state: PlaybackUiState) {
        if (state.songId == null || state.queue.isEmpty()) {
            // Empty at launch (before the restore) keeps the saved point; emptied after holding a
            // queue (every song removed) means there is nothing to come back to.
            if (saved != null && state.queue.isEmpty()) stopped()
            return
        }
        val songId = state.songId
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
