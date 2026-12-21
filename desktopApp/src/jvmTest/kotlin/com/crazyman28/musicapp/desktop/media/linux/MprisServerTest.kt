package com.crazyman28.musicapp.desktop.media.linux

import com.crazyman28.musicapp.desktop.media.MediaCommand
import com.crazyman28.musicapp.playback.PlaybackUiState
import java.util.concurrent.CopyOnWriteArrayList
import java.util.concurrent.LinkedBlockingQueue
import java.util.concurrent.TimeUnit
import kotlin.test.AfterTest
import kotlin.test.Test
import kotlin.test.assertEquals
import kotlin.test.assertNotNull
import kotlin.test.assertTrue
import kotlinx.coroutines.CoroutineScope
import kotlinx.coroutines.Dispatchers
import kotlinx.coroutines.SupervisorJob
import kotlinx.coroutines.cancel
import kotlinx.coroutines.flow.MutableStateFlow
import org.freedesktop.dbus.DBusPath
import org.freedesktop.dbus.connections.impl.DBusConnection
import org.freedesktop.dbus.connections.impl.DBusConnectionBuilder
import org.freedesktop.dbus.interfaces.Properties
import org.freedesktop.dbus.types.Variant

class MprisServerTest {
    private val bus = PrivateSessionBus()
    private val scope = CoroutineScope(SupervisorJob() + Dispatchers.Default)
    private val serverConnection: DBusConnection = DBusConnectionBuilder.forAddress(bus.address).withShared(false).build()
    private val client: DBusConnection = DBusConnectionBuilder.forAddress(bus.address).withShared(false).build()

    private val state = MutableStateFlow(
        PlaybackUiState(
            connected = true, songId = 42, title = "Voyager", artist = "Daft Punk",
            artworkUrl = "https://example.com/a.jpg", isPlaying = true, positionMs = 1_000, durationMs = 227_000,
        ),
    )
    private val volume = MutableStateFlow(80)
    private val commands = CopyOnWriteArrayList<String>()
    private val server = MprisServer(
        connection = serverConnection,
        state = state,
        volume = volume,
        onCommand = { commands += it.name },
        onSeekTo = { commands += "seek:$it" },
        onSetVolume = { commands += "volume:$it" },
        onRaise = { commands += "raise" },
        onQuit = { commands += "quit" },
        dispatch = { it() },
        scope = scope,
    )

    @AfterTest
    fun tearDown() {
        server.close()
        scope.cancel()
        client.close()
        serverConnection.close()
        bus.close()
    }

    private fun properties(): Properties = client.getRemoteObject(MprisServer.BUS_NAME, MprisServer.OBJECT_PATH, Properties::class.java)

    private fun player(): MediaPlayer2Player = client.getRemoteObject(MprisServer.BUS_NAME, MprisServer.OBJECT_PATH, MediaPlayer2Player::class.java)

    @Test
    fun `musicapp appears on the bus as an mpris player`() {
        server.start()
        assertEquals(MprisServer.BUS_NAME, server.busName)
        assertEquals("MusicApp", properties().Get<Any>(MprisServer.ROOT_INTERFACE, "Identity"))
        assertEquals("musicapp", properties().Get<Any>(MprisServer.ROOT_INTERFACE, "DesktopEntry"))
        assertEquals(true, properties().Get<Any>(MprisServer.PLAYER_INTERFACE, "CanControl"))
    }

    @Test
    fun `the desktop sees the song, its status and position`() {
        server.start()
        assertEquals("Playing", properties().Get<Any>(MprisServer.PLAYER_INTERFACE, "PlaybackStatus"))
        val metadata = properties().Get<Any>(MprisServer.PLAYER_INTERFACE, "Metadata") as Map<*, *>
        assertEquals("Voyager", metadata["xesam:title"].unwrapped())
        assertEquals(listOf("Daft Punk"), metadata["xesam:artist"].unwrapped())
        assertEquals("https://example.com/a.jpg", metadata["mpris:artUrl"].unwrapped())
        assertEquals(227_000_000L, metadata["mpris:length"].unwrapped())
        assertEquals("/com/crazyman28/musicapp/track/42", metadata["mpris:trackid"].unwrapped().toString())
        assertEquals(1_000_000L, properties().Get<Any>(MprisServer.PLAYER_INTERFACE, "Position"))
        assertEquals(0.8, properties().Get<Any>(MprisServer.PLAYER_INTERFACE, "Volume"))
    }

    @Test
    fun `media keys and the panel widget control playback`() {
        server.start()
        player().PlayPause()
        player().Next()
        player().Previous()
        player().Pause()
        player().Play()
        player().Stop()
        player().Seek(5_000_000L)
        player().SetPosition(DBusPath("/com/crazyman28/musicapp/track/42"), 30_000_000L)
        player().SetPosition(DBusPath("/com/crazyman28/musicapp/track/1"), 1L) // stale track: ignored
        properties().Set(MprisServer.PLAYER_INTERFACE, "Volume", 0.25)
        assertEquals(
            listOf("PLAY_PAUSE", "NEXT", "PREVIOUS", "PAUSE", "PLAY", "STOP", "seek:6000", "seek:30000", "volume:25"),
            commands.toList(),
        )
    }

    @Test
    fun `song changes are announced with PropertiesChanged`() {
        server.start()
        val changes = LinkedBlockingQueue<Map<String, Variant<*>>>()
        client.addSigHandler(Properties.PropertiesChanged::class.java) { signal ->
            if (signal.interfaceName == MprisServer.PLAYER_INTERFACE) changes += signal.propertiesChanged
        }
        Thread.sleep(200)
        state.value = state.value.copy(songId = 43, title = "Digital Love", isPlaying = false)
        var found: Map<String, Variant<*>>? = null
        val deadline = System.nanoTime() + TimeUnit.SECONDS.toNanos(5)
        while (found == null && System.nanoTime() < deadline) {
            val next = changes.poll(200, TimeUnit.MILLISECONDS) ?: continue
            if (next["PlaybackStatus"]?.value == "Paused") found = next
        }
        assertNotNull(found, "PropertiesChanged with the new status")
        val metadata = found["Metadata"].unwrapped() as Map<*, *>
        assertEquals("Digital Love", metadata["xesam:title"].unwrapped())
    }

    @Test
    fun `raise and quit reach the window`() {
        server.start()
        val root = client.getRemoteObject(MprisServer.BUS_NAME, MprisServer.OBJECT_PATH, MediaPlayer2::class.java)
        root.Raise()
        root.Quit()
        assertTrue(commands.containsAll(listOf("raise", "quit")))
    }
}

/** dbus-java hands nested variants back either wrapped or as plain values, depending on the path. */
private fun Any?.unwrapped(): Any? = (this as? Variant<*>)?.value ?: this
