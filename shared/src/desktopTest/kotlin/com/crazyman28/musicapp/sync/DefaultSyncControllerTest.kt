package com.crazyman28.musicapp.sync

import com.crazyman28.musicapp.data.sync.ConnectResult
import com.crazyman28.musicapp.data.sync.SyncHostKind
import com.crazyman28.musicapp.data.sync.SyncProblem
import kotlin.test.Test
import kotlin.test.assertEquals
import kotlin.test.assertFalse
import kotlin.test.assertIs
import kotlin.test.assertNotNull
import kotlin.test.assertNull
import kotlin.test.assertTrue
import kotlinx.coroutines.CoroutineScope
import kotlinx.coroutines.Dispatchers
import kotlinx.coroutines.SupervisorJob
import kotlinx.coroutines.cancel
import kotlinx.coroutines.flow.MutableStateFlow
import kotlinx.coroutines.flow.emptyFlow
import kotlinx.coroutines.flow.first
import kotlinx.coroutines.withTimeout

/** The sync screen's controller against a real engine and a real hub: what the user would see. */
class DefaultSyncControllerTest {

    private fun TestDevice.controller(scope: CoroutineScope, started: Boolean = false): DefaultSyncController {
        // Auto-sync is off: only the pass connect() asks for runs, so the test controls the timing.
        val coordinator = SyncCoordinator(engine, scope, MutableStateFlow(false), emptyFlow(), startDelayMs = 3_600_000L)
        if (started) coordinator.start()
        return DefaultSyncController(engine, coordinator, scope, deviceName = { "Test device" }, platform = "test")
    }

    private fun <T> withScope(block: suspend (CoroutineScope) -> T) {
        val scope = CoroutineScope(SupervisorJob() + Dispatchers.Default)
        try {
            kotlinx.coroutines.runBlocking { block(scope) }
        } finally {
            scope.cancel()
        }
    }

    @Test
    fun connectingWithAValidLinkPairsAndShowsTheHub() = withSync(listOf("A")) { hub, (device), _ ->
        withScope { scope ->
            val controller = device.controller(scope, started = true)
            assertNull(controller.connection.value)

            val result = controller.connect(hub.link().encode())

            val connected = assertIs<ConnectResult.Connected>(result)
            assertEquals("Test hub", connected.connection.hubName)
            assertEquals(SyncHostKind.RELAY, connected.connection.kind)
            assertFalse(connected.connection.isLocalHost)
            assertEquals("Test hub", withTimeout(5_000) { controller.connection.first { it != null } }!!.hubName)

            // connect() starts the first sync by itself.
            val status = withTimeout(20_000) { controller.status.first { it.lastSuccessAt != null } }
            assertNull(status.problem)
        }
    }

    @Test
    fun aMessyPastedLinkIsAccepted_andGarbageIsRefusedWithAHelpfulMessage() = withSync(listOf("A")) { hub, (device), _ ->
        withScope { scope ->
            val controller = device.controller(scope)
            val refused = assertIs<ConnectResult.Failed>(controller.connect("hello world"))
            assertTrue("pairing link" in refused.message, refused.message)
            assertNull(controller.connection.value, "a refused link must not connect anything")

            // Chat apps and terminals add whitespace around a pasted link.
            val accepted = controller.connect("  \n" + hub.link().encode() + "\n ")
            assertIs<ConnectResult.Connected>(accepted)
        }
    }

    @Test
    fun aCodeThatWasAlreadyUsedExplainsItself() = withSync(listOf("A", "B")) { hub, (a, b), _ ->
        withScope { scope ->
            val link = hub.link()
            assertIs<ConnectResult.Connected>(a.controller(scope).connect(link.encode()))

            val reused = assertIs<ConnectResult.Failed>(b.controller(scope).connect(link.encode()))
            assertTrue("already been used" in reused.message || "expired" in reused.message, reused.message)
        }
    }

    @Test
    fun anUnreachableHostSaysSo_andNothingIsSaved() = withSync(listOf("A")) { hub, (device), _ ->
        withScope { scope ->
            val link = hub.link()
            hub.stop()
            val failed = assertIs<ConnectResult.Failed>(device.controller(scope).connect(link.encode()))
            assertTrue("Test hub" in failed.message, failed.message)
            assertNull(device.engine.connection())
        }
    }

    @Test
    fun connectingWhileConnectedIsRefused() = withSync(listOf("A")) { hub, (device), _ ->
        withScope { scope ->
            val controller = device.controller(scope)
            assertIs<ConnectResult.Connected>(controller.connect(hub.link().encode()))
            val second = assertIs<ConnectResult.Failed>(controller.connect(hub.link().encode()))
            assertTrue("Disconnect" in second.message, second.message)
        }
    }

    @Test
    fun disconnectingForgetsTheHubButKeepsTheLibrary() = withSync(listOf("A")) { hub, (device), _ ->
        withScope { scope ->
            device.addSong("song-one")
            val controller = device.controller(scope)
            assertIs<ConnectResult.Connected>(controller.connect(hub.link().encode()))
            device.sync()

            controller.disconnect()

            assertNull(controller.connection.value)
            assertNull(withTimeout(5_000) { controller.connection.first { it == null } })
            assertEquals(setOf("song-one"), device.songTitles().keys)
        }
    }

    @Test
    fun anOfflineHostShowsAsAProblemNotAFailure() = withSync(listOf("A")) { hub, (device), _ ->
        withScope { scope ->
            val controller = device.controller(scope)
            assertIs<ConnectResult.Connected>(controller.connection.let { controller.connect(hub.link().encode()) })
            hub.stop()
            device.sync()
            val status = withTimeout(5_000) { controller.status.first { it.problem != null } }
            assertIs<SyncProblem.Offline>(status.problem)
        }
    }

    @Test
    fun aRemovedDeviceShowsAsRevoked() = withSync(listOf("A")) { hub, (device), _ ->
        withScope { scope ->
            val controller = device.controller(scope)
            assertIs<ConnectResult.Connected>(controller.connect(hub.link().encode()))
            val id = assertNotNull(device.engine.connection()).deviceId
            assertTrue(hub.host.revoke(id))
            device.sync()
            val status = withTimeout(5_000) { controller.status.first { it.problem != null } }
            assertEquals(SyncProblem.Revoked, status.problem)
        }
    }

    @Test
    fun onlyTheHostsOwnConnectionCountsAsLocal() {
        fun connection(local: Boolean, kind: String = "pc") = HubConnection(
            hubId = "h", kind = kind, name = "n", fingerprint = "f", addresses = listOf("127.0.0.1:8443"), deviceId = "d", deviceToken = "t",
            isLocalHost = local,
        )
        assertTrue(connection(local = true).toInfo().isLocalHost)
        // Pairing with a relay that happens to run on this machine is still pairing: it can be disconnected.
        assertFalse(connection(local = false).toInfo().isLocalHost)
        assertEquals(SyncHostKind.PC, connection(local = true).toInfo().kind)
        assertEquals(SyncHostKind.RELAY, connection(local = false, kind = "relay").toInfo().kind)
    }

    @Test
    fun aConnectionSavedByAnOlderVersionStillLoads() {
        val old = """{"hubId":"h","kind":"pc","name":"n","fingerprint":"f","addresses":["1.2.3.4:5"],"deviceId":"d","deviceToken":"t"}"""
        val loaded = assertNotNull(HubConnection.fromJson(old))
        assertFalse(loaded.isLocalHost)
    }

    @Test
    fun theComputersNameIsLookedUpOffTheCallersThread() = withSync(listOf("A")) { hub, (device), _ ->
        withScope { scope ->
            var lookedUpOn: String? = null
            val coordinator = SyncCoordinator(device.engine, scope, MutableStateFlow(false), emptyFlow(), startDelayMs = 3_600_000L)
            val controller = DefaultSyncController(
                device.engine, coordinator, scope,
                deviceName = { lookedUpOn = Thread.currentThread().name; "Slow-to-resolve host" },
                platform = "test",
            )
            // The caller is the test's own thread (standing in for the UI thread).
            val caller = Thread.currentThread().name
            assertIs<ConnectResult.Connected>(controller.connect(hub.link().encode()))
            assertNotNull(lookedUpOn)
            assertTrue(lookedUpOn != caller, "the name lookup ran on the caller's thread ($caller)")
        }
    }

    @Test
    fun theHubConnectionNeverPrintsItsToken() {
        val connection = HubConnection("h", "pc", "n", "f", listOf("1.2.3.4:5"), "d", "super-secret-token")
        assertFalse("super-secret-token" in connection.toString())
    }
}
