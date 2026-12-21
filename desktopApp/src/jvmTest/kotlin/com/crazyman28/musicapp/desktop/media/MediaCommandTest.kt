package com.crazyman28.musicapp.desktop.media

import com.crazyman28.musicapp.data.db.SongEntity
import com.crazyman28.musicapp.playback.PlaybackManager
import com.crazyman28.musicapp.playback.PlaybackUiState
import kotlin.test.Test
import kotlin.test.assertEquals
import kotlin.test.assertNull
import kotlinx.coroutines.flow.MutableStateFlow
import kotlinx.coroutines.flow.StateFlow

class MediaCommandTest {

    @Test
    fun `play does not pause a song that is already playing`() {
        val playback = RecordingPlayback(isPlaying = true)
        MediaCommand.PLAY.applyTo(playback)
        assertEquals(emptyList(), playback.calls)
    }

    @Test
    fun `play resumes a paused song`() {
        val playback = RecordingPlayback(isPlaying = false)
        MediaCommand.PLAY.applyTo(playback)
        assertEquals(listOf("toggle"), playback.calls)
    }

    @Test
    fun `pause only pauses`() {
        val paused = RecordingPlayback(isPlaying = false)
        MediaCommand.PAUSE.applyTo(paused)
        assertEquals(emptyList(), paused.calls)
        val playing = RecordingPlayback(isPlaying = true)
        MediaCommand.PAUSE.applyTo(playing)
        assertEquals(listOf("toggle"), playing.calls)
    }

    @Test
    fun `play pause always flips and the rest go straight through`() {
        val playback = RecordingPlayback(isPlaying = true)
        MediaCommand.PLAY_PAUSE.applyTo(playback)
        MediaCommand.NEXT.applyTo(playback)
        MediaCommand.PREVIOUS.applyTo(playback)
        assertEquals(listOf("toggle", "next", "previous"), playback.calls)
    }

    @Test
    fun `stop pauses rather than clearing the queue`() {
        // A stray Stop key must not throw away what the user queued up; it behaves like pause.
        val playback = RecordingPlayback(isPlaying = true)
        MediaCommand.STOP.applyTo(playback)
        assertEquals(listOf("toggle"), playback.calls)
    }

    @Test
    fun `smtc buttons map to commands`() {
        assertEquals(MediaCommand.PLAY, MediaCommand.fromSmtcButton(0))
        assertEquals(MediaCommand.PAUSE, MediaCommand.fromSmtcButton(1))
        assertEquals(MediaCommand.STOP, MediaCommand.fromSmtcButton(2))
        assertEquals(MediaCommand.NEXT, MediaCommand.fromSmtcButton(6))
        assertEquals(MediaCommand.PREVIOUS, MediaCommand.fromSmtcButton(7))
        assertNull(MediaCommand.fromSmtcButton(3), "record")
        assertNull(MediaCommand.fromSmtcButton(42))
    }

    @Test
    fun `windows media keys map to commands`() {
        assertEquals(MediaCommand.PLAY_PAUSE, MediaCommand.fromWindowsVirtualKey(0xB3))
        assertEquals(MediaCommand.NEXT, MediaCommand.fromWindowsVirtualKey(0xB0))
        assertEquals(MediaCommand.PREVIOUS, MediaCommand.fromWindowsVirtualKey(0xB1))
        assertEquals(MediaCommand.STOP, MediaCommand.fromWindowsVirtualKey(0xB2))
        // Volume keys (0xAD-0xAF) stay with Windows: the app must not fight the system volume.
        assertNull(MediaCommand.fromWindowsVirtualKey(0xAF))
        assertNull(MediaCommand.fromWindowsVirtualKey(0xAE))
    }
}

internal class RecordingPlayback(isPlaying: Boolean, songId: Long? = 1L) : PlaybackManager {
    val calls = mutableListOf<String>()
    override val state: StateFlow<PlaybackUiState> =
        MutableStateFlow(PlaybackUiState(connected = true, songId = songId, isPlaying = isPlaying))

    override fun playSong(songs: List<SongEntity>, startIndex: Int) { calls += "playSong" }
    override fun playShuffled(songs: List<SongEntity>) { calls += "playShuffled" }
    override fun playNext(song: SongEntity) { calls += "playNext" }
    override fun addToQueue(song: SongEntity) { calls += "addToQueue" }
    override fun removeFromQueue(index: Int) { calls += "removeFromQueue" }
    override fun removeSongEverywhere(songId: Long) { calls += "removeSongEverywhere" }
    override fun skipToQueueIndex(index: Int) { calls += "skipTo" }
    override fun togglePlayPause() { calls += "toggle" }
    override fun seekTo(positionMs: Long) { calls += "seek:$positionMs" }
    override fun skipNext() { calls += "next" }
    override fun skipPrevious() { calls += "previous" }
    override fun toggleShuffle() { calls += "shuffle" }
    override fun cycleRepeatMode() { calls += "repeat" }
    override fun stop() { calls += "stop" }
}
