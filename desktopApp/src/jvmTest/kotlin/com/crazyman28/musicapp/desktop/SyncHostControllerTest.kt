package com.crazyman28.musicapp.desktop

import com.crazyman28.musicapp.data.settings.KeyValueStore
import com.crazyman28.musicapp.desktop.sync.HostState
import com.crazyman28.musicapp.desktop.sync.SyncHostController
import com.crazyman28.musicapp.relay.HubHost
import com.crazyman28.musicapp.sync.HubConnection
import com.crazyman28.musicapp.sync.SyncConnectionManager
import com.crazyman28.musicapp.sync.SyncCoordinator
import com.crazyman28.musicapp.sync.SyncOutcome
import com.crazyman28.musicapp.sync.SyncRunner
import com.crazyman28.musicapp.sync.SyncSummary
import com.crazyman28.musicapp.sync.protocol.PairingLink
import java.io.File
import java.net.ServerSocket
import java.nio.file.Files
import kotlin.test.AfterTest
import kotlin.test.Test
import kotlin.test.assertEquals
import kotlin.test.assertFalse
import kotlin.test.assertNotEquals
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
import kotlinx.coroutines.runBlocking
import kotlinx.coroutines.withTimeout

private class MemoryStore : KeyValueStore {
    private val values = HashMap<String, Any?>()
    override fun getString(key: String, default: String?) = values[key] as String? ?: default
    override fun putString(key: String, value: String?) { values[key] = value }
    override fun getBoolean(key: String, default: Boolean) = values[key] as Boolean? ?: default
    override fun putBoolean(key: String, value: Boolean) { values[key] = value }
    override fun getLong(key: String, default: Long) = values[key] as Long? ?: default
    override fun putLong(key: String, value: Long) { values[key] = value }
}

private class MemoryConnections(var current: HubConnection? = null) : SyncConnectionManager {
    var adopted = 0
    /** Makes saving the connection fail, as a full disk or an unwritable secrets folder would. */
    var failOnAdopt: Exception? = null
    override fun connection() = current
    override suspend fun adopt(connection: HubConnection) {
        failOnAdopt?.let { throw it }
        adopted++
        current = connection
    }
    override suspend fun disconnect(tellHub: Boolean) {
        current = null
    }
}

private class IdleRunner : SyncRunner {
    var runs = 0
    override val isConnected = true
    override suspend fun runOnce(): SyncOutcome {
        runs++
        return SyncOutcome.Success(SyncSummary())
    }
}

/** "Host sync on this computer" against a real hub on loopback: what the switch and the pairing code really do. */
class SyncHostControllerTest {
    private val root: File = Files.createTempDirectory("host-test").toFile()
    private val scope = CoroutineScope(SupervisorJob() + Dispatchers.Default)
    private val settings = MemoryStore()
    private val connections = MemoryConnections()
    private val hubs = ArrayList<HubHost>()
    private val blockers = ArrayList<ServerSocket>()

    @AfterTest
    fun cleanUp() {
        blockers.forEach { runCatching { it.close() } }
        hubs.forEach { runCatching { it.close() } }
        scope.cancel()
        root.deleteRecursively()
    }

    private fun freePort(): Int = ServerSocket(0).use { it.localPort }

    private fun controller(
        port: Int = freePort(),
        connections: MemoryConnections = this.connections,
        settings: KeyValueStore = this.settings,
    ): SyncHostController {
        val coordinator = SyncCoordinator(IdleRunner(), scope, MutableStateFlow(false), emptyFlow(), startDelayMs = 3_600_000L)
        return SyncHostController(
            connections = connections,
            coordinator = coordinator,
            settings = settings,
            hubDir = { File(root, "hub").apply { mkdirs() } },
            musicDir = { File(root, "music").apply { mkdirs() } },
            scope = scope,
            hostName = { "Test PC" },
            defaultPort = port,
            hubFactory = { config -> HubHost(config.copy(bindHost = "127.0.0.1")).also { hubs += it } },
        )
    }

    private suspend fun SyncHostController.await(what: String, predicate: (HostState) -> Boolean): HostState =
        try {
            withTimeout(15_000) { state.first { predicate(it) } }
        } catch (e: Exception) {
            throw AssertionError("Timed out waiting for $what; state was ${state.value}", e)
        }

    @Test
    fun switchingItOnStartsTheHubAndMakesThisComputerItsFirstDevice() = runBlocking {
        val host = controller()
        host.setEnabled(true)
        val running = host.await("the hub to run") { it.running }

        assertTrue(running.enabled)
        assertNotNull(running.port)
        assertTrue(settings.getBoolean(SyncHostController.KEY_ENABLED, false), "the choice is remembered")

        val local = assertNotNull(connections.current)
        assertTrue(local.isLocalHost)
        assertEquals(listOf("127.0.0.1:${running.port}"), local.addresses)
        assertEquals("pc", local.kind)
        // The credentials really work against the hub, so this computer syncs like any other device.
        val device = assertNotNull(hubs.last().store.authenticate(local.deviceToken))
        assertEquals(local.deviceId, device.id)
        assertEquals(1, running.devices.size)
        assertTrue(running.devices.single().isThisComputer)
    }

    @Test
    fun aPairingCodeIsASingleUseLinkThatTheHubAccepts() = runBlocking {
        val host = controller()
        host.setEnabled(true)
        host.await("the hub to run") { it.running }

        host.showPairingCode()
        val shown = host.await("a pairing code") { it.offer != null }
        val offer = assertNotNull(shown.offer)
        val link = PairingLink.parse(offer.link)
        assertEquals(hubs.last().hubId, link.hubId)
        assertEquals(hubs.last().fingerprint, link.fingerprint)
        assertTrue(offer.qr.size > 20, "a real QR code was made")
        assertTrue(offer.expiresAt > System.currentTimeMillis())

        // A phone uses the code; the code must vanish from the screen and the phone must show up.
        assertNotNull(hubs.last().store.redeemPairingToken(link.token, "Pixel", "android"))
        host.refresh()
        val paired = host.await("the phone to appear") { it.justPaired != null }
        assertEquals("Pixel", paired.justPaired)
        assertNull(paired.offer, "a used code must not stay on screen")
        assertEquals(setOf("Test PC", "Pixel"), paired.devices.map { it.name }.toSet())
        assertNull(hubs.last().store.redeemPairingToken(link.token, "Thief", "android"), "the code works once")
    }

    @Test
    fun hidingTheCodeWithdrawsItForGood() = runBlocking {
        val host = controller()
        host.setEnabled(true)
        host.await("the hub to run") { it.running }
        host.showPairingCode()
        val offer = assertNotNull(host.await("a pairing code") { it.offer != null }.offer)

        host.hidePairingCode()
        host.await("the code to go") { it.offer == null }

        // Someone who photographed the QR code before it was hidden gets nowhere.
        assertNull(hubs.last().store.redeemPairingToken(offer.token, "Photographer", "android"))
        assertEquals(setOf("Test PC"), host.state.value.devices.map { it.name }.toSet())
    }

    @Test
    fun showingANewCodeWithdrawsTheOldOne() = runBlocking {
        val host = controller()
        host.setEnabled(true)
        host.await("the hub to run") { it.running }
        host.showPairingCode()
        val first = assertNotNull(host.await("the first code") { it.offer != null }.offer)

        host.showPairingCode()
        val second = assertNotNull(host.await("a second code") { it.offer != null && it.offer!!.token != first.token }.offer)

        assertNull(hubs.last().store.redeemPairingToken(first.token, "Old", "android"), "only one code is live at a time")
        assertNotNull(hubs.last().store.redeemPairingToken(second.token, "New", "android"))
        Unit // JUnit 4 needs a Unit-returning test method
    }

    @Test
    fun aFailureAfterTheHubOpenedDoesNotLeaveItRunning() = runBlocking {
        val port = freePort()
        connections.failOnAdopt = java.io.IOException("disk full")
        val host = controller(port = port)
        host.setEnabled(true)
        val failed = host.await("an error") { it.error != null }
        assertFalse(failed.running)
        assertTrue("disk full" in failed.error!!, failed.error)
        assertFalse("already using" in failed.error!!, "the app's own leaked hub must not be blamed on another program")
        assertFalse(failed.busy)
        // The port is free again, so nothing is left bound or open.
        ServerSocket(port).close()

        // Fixing the problem and trying again just works.
        connections.failOnAdopt = null
        host.setEnabled(false)
        host.await("it to be off") { !it.enabled }
        host.setEnabled(true)
        assertTrue(host.await("the hub to run") { it.running && it.error == null }.running)
    }

    @Test
    fun removingADeviceRevokesItsAccess_butNotThisComputers() = runBlocking {
        val host = controller()
        host.setEnabled(true)
        host.await("the hub to run") { it.running }
        host.showPairingCode()
        val link = PairingLink.parse(assertNotNull(host.await("a pairing code") { it.offer != null }.offer).link)
        val phone = assertNotNull(hubs.last().store.redeemPairingToken(link.token, "Pixel", "android"))
        host.refresh()
        host.await("the phone to appear") { s -> s.devices.any { it.name == "Pixel" } }

        host.revoke(connections.current!!.deviceId)
        host.refresh()
        Thread.sleep(300)
        assertEquals(2, host.state.value.devices.size, "this computer cannot remove itself")

        host.revoke(phone.deviceId)
        val after = host.await("the phone to be removed") { s -> s.devices.none { it.name == "Pixel" } }
        assertEquals(listOf("Test PC"), after.devices.map { it.name })
        assertNull(hubs.last().store.authenticate(phone.deviceToken), "its token stopped working")
    }

    @Test
    fun switchingItOffStopsTheHubAndForgetsTheLocalConnection() = runBlocking {
        val host = controller()
        host.setEnabled(true)
        val running = host.await("the hub to run") { it.running }
        val port = running.port!!

        host.setEnabled(false)
        val stopped = host.await("the hub to stop") { !it.running && !it.enabled }
        assertNull(stopped.offer)
        assertNull(connections.current, "no connection to a hub that is not there")
        assertFalse(settings.getBoolean(SyncHostController.KEY_ENABLED, true))
        // The port is free again.
        ServerSocket(port).close()
    }

    @Test
    fun hostingResumesAtNextLaunch_onTheSamePort_withoutAddingAnotherDevice() = runBlocking {
        val first = controller()
        first.setEnabled(true)
        val port = first.await("the hub to run") { it.running }.port!!
        first.shutdown() // the app closes; the choice stays

        val second = controller(port = freePort())
        assertTrue(second.state.value.enabled)
        second.startIfEnabled()
        val again = second.await("the hub to run again") { it.running }

        assertEquals(port, again.port, "paired devices remember the port, so it must not move")
        assertEquals(1, connections.adopted, "this computer keeps its place; it is not registered twice")
        assertEquals(1, again.devices.size)
    }

    @Test
    fun aTakenPortOnTheFirstRunMovesToAFreeOne() = runBlocking {
        val taken = ServerSocket(0).also { blockers += it }
        val host = controller(port = taken.localPort)
        host.setEnabled(true)
        val running = host.await("the hub to run") { it.running }
        assertNotEquals(taken.localPort, running.port)
        assertNull(running.error)
    }

    @Test
    fun aTakenPortAfterDevicesPairedIsReportedNotMoved() = runBlocking {
        val first = controller()
        first.setEnabled(true)
        val port = first.await("the hub to run") { it.running }.port!!
        first.shutdown()

        blockers += ServerSocket(port)
        val second = controller(port = port)
        second.startIfEnabled()
        val failed = second.await("an error") { it.error != null }
        assertFalse(failed.running)
        assertTrue("port" in failed.error!!, failed.error)
    }

    @Test
    fun itRefusesWhileThisComputerIsSyncingWithSomeoneElsesHub() = runBlocking {
        connections.current = HubConnection("other", "relay", "Server relay", "fp", listOf("10.0.0.2:8443"), "dev", "token")
        val host = controller()
        host.setEnabled(true)
        val refused = host.await("an explanation") { it.error != null }
        assertFalse(refused.running)
        assertTrue("Server relay" in refused.error!!, refused.error)
        assertEquals("other", connections.current?.hubId, "the existing connection is untouched")
        assertEquals(0, hubs.size, "no hub was even started")
    }
}
