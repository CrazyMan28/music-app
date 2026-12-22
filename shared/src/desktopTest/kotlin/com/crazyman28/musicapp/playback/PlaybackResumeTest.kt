package com.crazyman28.musicapp.playback

import com.crazyman28.musicapp.data.db.SongEntity
import com.crazyman28.musicapp.data.settings.MemoryStore
import kotlin.test.Test
import kotlin.test.assertEquals
import kotlin.test.assertNull

/** "Resume where you left off": the queue and position survive the app being closed or killed. */
class PlaybackResumeTest {
    private fun song(id: Long) = SongEntity(
        id = id, title = "Song $id", artist = "Artist", sourceVideoId = "v$id", localUri = "file:///s$id.m4a",
        durationMs = 200_000L, addedAt = 0L, sourceFormat = "m4a",
    )

    @Test
    fun aSavedQueueAndPositionComeBack() {
        val store = MemoryStore()
        PlaybackResumeStore(store).save(ResumePoint(listOf(3L, 1L, 2L), index = 1, positionMs = 42_000L))

        assertEquals(ResumePoint(listOf(3L, 1L, 2L), 1, 42_000L), PlaybackResumeStore(store).load())
    }

    @Test
    fun aSaveIsOneWriteSoAKillCanNeverTearIt() {
        // Android can kill the app between two writes: queue, index and position go together.
        val store = MemoryStore()
        var writes = 0
        val counting = object : com.crazyman28.musicapp.data.settings.KeyValueStore by store {
            override fun putString(key: String, value: String?) { writes++; store.putString(key, value) }
            override fun putLong(key: String, value: Long) { writes++; store.putLong(key, value) }
        }
        PlaybackResumeStore(counting).save(ResumePoint(listOf(3L, 1L, 2L), index = 1, positionMs = 42_000L))
        assertEquals(1, writes)
        assertEquals(ResumePoint(listOf(3L, 1L, 2L), 1, 42_000L), PlaybackResumeStore(store).load())
    }

    @Test
    fun aPointSavedByThePreviousVersionStillLoads() {
        val store = MemoryStore()
        store.putString("playback.resume.queue", "3,1,2")
        store.putLong("playback.resume.index", 2L)
        store.putLong("playback.resume.position", 7_000L)
        assertEquals(ResumePoint(listOf(3L, 1L, 2L), 2, 7_000L), PlaybackResumeStore(store).load())

        PlaybackResumeStore(store).save(null) // and stopping forgets it too
        assertNull(PlaybackResumeStore(store).load())
    }

    @Test
    fun stoppingForgetsIt() {
        val store = MemoryStore()
        val resume = PlaybackResumeStore(store)
        resume.save(ResumePoint(listOf(1L), 0, 5_000L))
        resume.save(null)
        assertNull(PlaybackResumeStore(store).load())
    }

    @Test
    fun nothingSavedOrGarbageIsNothingToResume() {
        val store = MemoryStore()
        assertNull(PlaybackResumeStore(store).load())
        store.putString("playback.resume.queue", "1,x,3")
        assertNull(PlaybackResumeStore(store).load())
        store.putString("playback.resume.queue", "")
        assertNull(PlaybackResumeStore(store).load())
    }

    @Test
    fun restoresTheSongsInQueueOrder() {
        val restored = ResumePoint(listOf(3L, 1L, 2L), 1, 42_000L).restore(listOf(song(1), song(2), song(3)))!!
        assertEquals(listOf(3L, 1L, 2L), restored.songs.map { it.id })
        assertEquals(1, restored.index)
        assertEquals(42_000L, restored.positionMs)
    }

    @Test
    fun songsDeletedSinceAreSkipped() {
        // Song 3 (before the current one) is gone: the current song keeps its place and position.
        val restored = ResumePoint(listOf(3L, 1L, 2L), 1, 42_000L).restore(listOf(song(1), song(2)))!!
        assertEquals(listOf(1L, 2L), restored.songs.map { it.id })
        assertEquals(0, restored.index)
        assertEquals(42_000L, restored.positionMs)
    }

    @Test
    fun ifTheCurrentSongWasDeletedTheNextOneStartsFromTheTop() {
        val restored = ResumePoint(listOf(3L, 1L, 2L), 1, 42_000L).restore(listOf(song(3), song(2)))!!
        assertEquals(listOf(3L, 2L), restored.songs.map { it.id })
        assertEquals(1, restored.index)
        assertEquals(0L, restored.positionMs)
    }

    @Test
    fun nothingLeftIsNothingToResume() {
        assertNull(ResumePoint(listOf(3L), 0, 1_000L).restore(emptyList()))
    }
    private fun playing(position: Long, index: Int = 0, playing: Boolean = true) = PlaybackUiState(
        connected = true, songId = listOf(1L, 2L)[index], isPlaying = playing, positionMs = position,
        durationMs = 200_000L, queue = listOf(song(1), song(2)), currentIndex = index,
    )

    @Test
    fun theTrackerSavesOnPauseAndSongChangeAndNowAndThenWhilePlaying() {
        val store = MemoryStore()
        val tracker = ResumeTracker(PlaybackResumeStore(store), saveEveryMs = 10_000L)
        val loaded = { PlaybackResumeStore(store).load() }

        tracker.onState(playing(0L))
        assertEquals(ResumePoint(listOf(1L, 2L), 0, 0L), loaded())
        tracker.onState(playing(4_000L))
        assertEquals(0L, loaded()!!.positionMs, "not on every tick")
        tracker.onState(playing(11_000L))
        assertEquals(11_000L, loaded()!!.positionMs, "but every few seconds, in case the app is killed")
        tracker.onState(playing(12_500L, playing = false))
        assertEquals(12_500L, loaded()!!.positionMs, "pausing saves straight away")
        tracker.onState(playing(0L, index = 1))
        assertEquals(1, loaded()!!.index)
    }

    @Test
    fun anEmptyPlayerNeverOverwritesWhatIsSaved() {
        // At launch the player is empty until the saved queue is put back: that must not erase it.
        val store = MemoryStore()
        PlaybackResumeStore(store).save(ResumePoint(listOf(1L, 2L), 1, 30_000L))
        val tracker = ResumeTracker(PlaybackResumeStore(store))
        tracker.onState(PlaybackUiState())
        tracker.onState(PlaybackUiState(connected = true))
        assertEquals(ResumePoint(listOf(1L, 2L), 1, 30_000L), PlaybackResumeStore(store).load())

        tracker.stopped()
        assertNull(PlaybackResumeStore(store).load())
    }
    @Test
    fun removingEverySongFromTheQueueForgetsIt() {
        val store = MemoryStore()
        val tracker = ResumeTracker(PlaybackResumeStore(store))
        tracker.onState(playing(5_000L))
        // The user removed the songs one by one until the queue was empty.
        tracker.onState(PlaybackUiState(connected = true, songId = null, queue = emptyList()))
        assertNull(PlaybackResumeStore(store).load())
    }
}
