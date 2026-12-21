package com.crazyman28.musicapp.desktop.media.linux

import com.crazyman28.musicapp.playback.PlaybackUiState
import kotlin.test.AfterTest
import kotlin.test.Test
import kotlin.test.assertEquals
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
    private fun player(isPlaying: Boolean): Pair<MprisServer, MutableStateFlow<PlaybackUiState>> {
        val state = MutableStateFlow(PlaybackUiState(connected = true, songId = 1, title = "Other", isPlaying = isPlaying))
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
}
