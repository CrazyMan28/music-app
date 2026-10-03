package com.crazyman28.musicapp.ui.sync

import com.crazyman28.musicapp.data.settings.AppPreferences
import com.crazyman28.musicapp.data.sync.ConnectResult
import com.crazyman28.musicapp.data.sync.SyncConnectionInfo
import com.crazyman28.musicapp.data.sync.SyncController
import com.crazyman28.musicapp.data.sync.SyncHostKind
import com.crazyman28.musicapp.data.sync.SyncStatus
import com.crazyman28.musicapp.sync.MemoryKeyValueStore
import kotlin.test.AfterTest
import kotlin.test.BeforeTest
import kotlin.test.Test
import kotlin.test.assertEquals
import kotlin.test.assertFalse
import kotlin.test.assertNull
import kotlin.test.assertTrue
import kotlinx.coroutines.CompletableDeferred
import kotlinx.coroutines.Dispatchers
import kotlinx.coroutines.ExperimentalCoroutinesApi
import kotlinx.coroutines.flow.MutableStateFlow
import kotlinx.coroutines.flow.StateFlow
import kotlinx.coroutines.test.UnconfinedTestDispatcher
import kotlinx.coroutines.test.resetMain
import kotlinx.coroutines.test.setMain

private class FakeController : SyncController {
    override val connection = MutableStateFlow<SyncConnectionInfo?>(null)
    override val status: StateFlow<SyncStatus> = MutableStateFlow(SyncStatus())
    val connectCalls = ArrayList<String>()
    var gate: CompletableDeferred<Unit>? = null
    var result: ConnectResult = ConnectResult.Connected(SyncConnectionInfo("Home PC", SyncHostKind.PC))
    var disconnects = 0
    var syncs = 0

    override suspend fun connect(linkText: String): ConnectResult {
        connectCalls += linkText
        gate?.await()
        return result
    }

    override suspend fun disconnect() {
        disconnects++
        connection.value = null
    }

    override fun syncNow() {
        syncs++
    }
}

@OptIn(ExperimentalCoroutinesApi::class)
class SyncViewModelTest {
    private val controller = FakeController()
    private val preferences = AppPreferences(MemoryKeyValueStore())

    @BeforeTest
    fun setUp() = Dispatchers.setMain(UnconfinedTestDispatcher())

    @AfterTest
    fun tearDown() = Dispatchers.resetMain()

    private fun viewModel() = SyncViewModel(controller, preferences)

    @Test
    fun theFormStartsEmptyAndCannotConnect() {
        val form = viewModel().form.value
        assertEquals("", form.linkText)
        assertFalse(form.canConnect)
    }

    @Test
    fun typingEnablesConnect_andClearsAnOldError() {
        val vm = viewModel()
        controller.result = ConnectResult.Failed("nope")
        vm.onLinkChanged("musicapp://pair?x")
        assertTrue(vm.form.value.canConnect)
        vm.connectFromField()
        assertEquals("nope", vm.form.value.error)

        vm.onLinkChanged("musicapp://pair?y")
        assertNull(vm.form.value.error, "editing the link dismisses the error about the previous one")
    }

    @Test
    fun aSuccessfulConnectResetsTheForm() {
        val vm = viewModel()
        vm.onLinkChanged("musicapp://pair?x")
        vm.connectFromField()
        assertEquals(listOf("musicapp://pair?x"), controller.connectCalls)
        assertEquals("", vm.form.value.linkText, "a used code should not linger in the field")
        assertFalse(vm.form.value.connecting)
        assertNull(vm.form.value.error)
    }

    @Test
    fun aFailureKeepsTheTextSoItCanBeCorrected() {
        val vm = viewModel()
        controller.result = ConnectResult.Failed("Couldn't reach the host")
        vm.onLinkChanged("musicapp://pair?x")
        vm.connectFromField()
        assertEquals("musicapp://pair?x", vm.form.value.linkText)
        assertEquals("Couldn't reach the host", vm.form.value.error)
        assertFalse(vm.form.value.connecting)
    }

    @Test
    fun aScannedCodeConnectsWithoutAnotherTap() {
        val vm = viewModel()
        vm.connectFromScan("musicapp://pair?scanned")
        assertEquals(listOf("musicapp://pair?scanned"), controller.connectCalls)
    }

    @Test
    fun aSecondSubmitWhilePairingIsIgnored() {
        val vm = viewModel()
        val gate = CompletableDeferred<Unit>()
        controller.gate = gate
        vm.onLinkChanged("musicapp://pair?x")
        vm.connectFromField()
        assertTrue(vm.form.value.connecting)
        assertFalse(vm.form.value.canConnect)

        vm.connectFromField()
        vm.connectFromScan("musicapp://pair?y")
        assertEquals(1, controller.connectCalls.size, "a one-time code must not be spent twice")

        gate.complete(Unit)
        assertFalse(vm.form.value.connecting)
    }

    @Test
    fun aScannerFailureIsShownInTheForm() {
        val vm = viewModel()
        vm.onScanFailed("Couldn't open the scanner")
        assertEquals("Couldn't open the scanner", vm.form.value.error)
    }

    @Test
    fun disconnectAndSyncNowGoToTheController() {
        val vm = viewModel()
        controller.connection.value = SyncConnectionInfo("Home PC", SyncHostKind.PC)
        vm.syncNow()
        vm.disconnect()
        assertEquals(1, controller.syncs)
        assertEquals(1, controller.disconnects)
        assertNull(vm.connection.value)
    }

    @Test
    fun theWifiOnlyOptionIsOfferedOnlyWhereTheDeviceCanTellWifiFromMobileData() {
        assertTrue(viewModel().supportsWifiOnly, "phones can tell")
        val computer = object : SyncController by controller {
            override val supportsWifiOnly = false
        }
        assertFalse(SyncViewModel(computer, preferences).supportsWifiOnly, "a computer cannot, so the switch would do nothing")
    }

    @Test
    fun theTogglesAreLocalPreferencesWithSafeDefaults() {
        val vm = viewModel()
        assertTrue(vm.autoSync.value, "automatic sync is on by default")
        assertTrue(vm.wifiOnly.value, "audio is Wi-Fi only by default, so a data plan is not spent unasked")
        vm.setAutoSync(false)
        vm.setWifiOnly(false)
        assertFalse(vm.autoSync.value)
        assertFalse(vm.wifiOnly.value)
        assertFalse(preferences.syncAuto.value)
    }
}
