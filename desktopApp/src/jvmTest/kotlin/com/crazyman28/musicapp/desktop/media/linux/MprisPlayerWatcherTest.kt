package com.crazyman28.musicapp.desktop.media.linux

import com.crazyman28.musicapp.desktop.media.MprisMetadata
import com.crazyman28.musicapp.playback.PlaybackUiState
import kotlin.test.AfterTest
import kotlin.test.Test
import kotlin.test.assertEquals
import kotlin.test.assertFalse
import kotlin.test.assertTrue
import kotlinx.coroutines.CoroutineScope
import kotlinx.coroutines.Dispatchers
import kotlinx.coroutines.SupervisorJob
import kotlinx.coroutines.cancel
import kotlinx.coroutines.flow.MutableStateFlow
import org.freedesktop.dbus.connections.impl.DBusConnection
import org.freedesktop.dbus.connections.impl.DBusConnectionBuilder

class MprisPlayerWatcherTest {
    private val bus = PrivateSessionBus()
    private val scope = CoroutineScope(SupervisorJob() + Dispatchers.Default)
    private val connections = mutableListOf<DBusConnection>()
    private val servers = mutableListOf<MprisServer>()

    @AfterTest
    fun tearDown() {
        servers.forEach { it.close() }
        scope.cancel()
        connections.forEach { it.close() }
        bus.close()
    }

    private fun connect() = DBusConnectionBuilder.forAddress(bus.address).withShared(false).build().also { connections += it }

    /** Another MPRIS player; reuses our server with a fresh bus connection, so it gets an ".instance" name. */
    private fun player(
        isPlaying: Boolean,
        song: PlaybackUiState = PlaybackUiState(connected = true, songId = 1, title = "Other"),
    ): Pair<MprisServer, MutableStateFlow<PlaybackUiState>> {
        val state = MutableStateFlow(song.copy(isPlaying = isPlaying))
        val server = MprisServer(connect(), state, null, {}, {}, {}, {}, {}, { it() }, scope).also { it.start(); servers += it }
        return server to state
    }

    @Test
    fun `other players are reported with whether they are playing, and we are not`() {
        val (ours, _) = player(isPlaying = true)
        val (other, otherState) = player(isPlaying = false)
        val watcher = MprisPlayerWatcher(connect()) { ours.busName }

        assertEquals(mapOf(other.busName!! to false), watcher.sample())
        otherState.value = otherState.value.copy(isPlaying = true)
        assertEquals(mapOf(other.busName!! to true), watcher.sample())
    }

    @Test
    fun `no other players means nothing to report`() {
        val (ours, _) = player(isPlaying = true)
        assertEquals(emptyMap(), MprisPlayerWatcher(connect()) { ours.busName }.sample())
    }

    @Test
    fun `a proxy player that mirrors our own track (playerctld) is not reported`() {
        val song = PlaybackUiState(connected = true, songId = 7, title = "Voyager", artist = "Daft Punk")
        val (ours, ourState) = player(isPlaying = true, song = song)
        // playerctld re-publishes the most recently active player - us - so it turns Playing with us.
        player(isPlaying = true, song = song)
        val (other, _) = player(isPlaying = true, song = PlaybackUiState(connected = true, songId = 9, title = "Podcast"))
        val watcher = MprisPlayerWatcher(connect(), ownBusName = { ours.busName }, ownMetadata = { MprisMetadata.metadata(ourState.value) })

        assertEquals(mapOf(other.busName!! to true), watcher.sample())
    }

    @Test
    fun `known proxy names are never counted as another app`() {
        assertTrue(MprisPlayerWatcher.isProxy("org.mpris.MediaPlayer2.playerctld"))
        assertTrue(MprisPlayerWatcher.isProxy("org.mpris.MediaPlayer2.playerctld.instance42"))
        assertTrue(MprisPlayerWatcher.isProxy("org.mpris.MediaPlayer2.mpris-proxy"))
        assertFalse(MprisPlayerWatcher.isProxy("org.mpris.MediaPlayer2.spotify"))
        assertFalse(MprisPlayerWatcher.isProxy("org.mpris.MediaPlayer2.firefox.instance_1_23"))
    }

    @Test
    fun `a player showing the same track id, or the same title and artist, mirrors ours`() {
        val ours = MprisMetadata.metadata(PlaybackUiState(connected = true, songId = 7, title = "Voyager", artist = "Daft Punk"))
        assertTrue(MprisPlayerWatcher.mirrors(ours, mapOf("mpris:trackid" to "/com/crazyman28/musicapp/track/7")))
        assertTrue(MprisPlayerWatcher.mirrors(ours, mapOf("mpris:trackid" to "/org/x/1", "xesam:title" to "Voyager", "xesam:artist" to listOf("Daft Punk"))))
        assertFalse(MprisPlayerWatcher.mirrors(ours, mapOf("mpris:trackid" to "/org/x/1", "xesam:title" to "Voyager", "xesam:artist" to listOf("Someone"))))
        assertFalse(MprisPlayerWatcher.mirrors(ours, emptyMap()))
        assertFalse(MprisPlayerWatcher.mirrors(MprisMetadata.metadata(PlaybackUiState(connected = true)), mapOf("mpris:trackid" to MprisMetadata.NO_TRACK)), "nothing loaded mirrors nothing")
    }
}
