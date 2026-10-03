package com.crazyman28.musicapp.desktop

import androidx.compose.foundation.background
import androidx.compose.foundation.layout.Box
import androidx.compose.foundation.layout.fillMaxSize
import androidx.compose.foundation.layout.fillMaxWidth
import androidx.compose.foundation.layout.padding
import androidx.compose.foundation.rememberScrollState
import androidx.compose.foundation.verticalScroll
import androidx.compose.runtime.Composable
import androidx.compose.ui.ExperimentalComposeUiApi
import androidx.compose.ui.ImageComposeScene
import androidx.compose.ui.Modifier
import androidx.compose.ui.unit.Density
import androidx.compose.ui.unit.dp
import com.crazyman28.musicapp.data.settings.AppPreferences
import com.crazyman28.musicapp.data.settings.KeyValueStore
import com.crazyman28.musicapp.data.sync.ConnectResult
import com.crazyman28.musicapp.data.sync.SyncConnectionInfo
import com.crazyman28.musicapp.data.sync.SyncController
import com.crazyman28.musicapp.data.sync.SyncHostKind
import com.crazyman28.musicapp.data.sync.SyncProblem
import com.crazyman28.musicapp.data.sync.SyncStatus
import com.crazyman28.musicapp.desktop.sync.HostState
import com.crazyman28.musicapp.desktop.sync.PairedDevice
import com.crazyman28.musicapp.desktop.sync.PairingOffer
import com.crazyman28.musicapp.desktop.sync.SyncHostContent
import com.crazyman28.musicapp.sync.protocol.QrCode
import androidx.compose.foundation.layout.width
import com.crazyman28.musicapp.ui.sync.QrCodeImage
import com.crazyman28.musicapp.ui.sync.SyncScreen
import com.crazyman28.musicapp.ui.sync.SyncViewModel
import com.crazyman28.musicapp.ui.theme.AccentOption
import com.crazyman28.musicapp.ui.theme.MusicAppTheme
import com.crazyman28.musicapp.ui.theme.MusicTheme
import java.io.File
import kotlin.test.Test
import kotlin.test.assertTrue
import kotlinx.coroutines.flow.MutableStateFlow
import org.jetbrains.skia.EncodedImageFormat
import org.jetbrains.skia.Image

private class ScreenFakeController(connection: SyncConnectionInfo?, status: SyncStatus) : SyncController {
    override val connection = MutableStateFlow(connection)
    override val status = MutableStateFlow(status)
    override suspend fun connect(linkText: String): ConnectResult = ConnectResult.Failed("not in this test")
    override suspend fun disconnect() {}
    override fun syncNow() {}
}

private class MemoryPrefs : KeyValueStore {
    private val values = HashMap<String, Any?>()
    override fun getString(key: String, default: String?) = values[key] as String? ?: default
    override fun putString(key: String, value: String?) { values[key] = value }
    override fun getBoolean(key: String, default: Boolean) = values[key] as Boolean? ?: default
    override fun putBoolean(key: String, value: Boolean) { values[key] = value }
    override fun getLong(key: String, default: Long) = values[key] as Long? ?: default
    override fun putLong(key: String, value: Long) { values[key] = value }
}

/**
 * Renders the Sync screen offscreen in each of its states. Android's UI cannot be exercised in CI, but
 * the same composables run on desktop, so this catches a screen that crashes while composing and, with
 * `SYNC_RENDER_OUT=<dir>` in the environment, writes PNGs to look at.
 */
@OptIn(ExperimentalComposeUiApi::class)
class SyncScreenRenderTest {
    private val outDir: File? = System.getenv("SYNC_RENDER_OUT")?.let(::File)?.also { it.mkdirs() }

    private fun render(name: String, height: Int = 900, content: @Composable () -> Unit) {
        val scene = ImageComposeScene(width = 480, height = height, density = Density(1f)) {
            // The app shell paints the background behind every screen; do the same here.
            MusicAppTheme(accent = AccentOption.fromName(null)) {
                Box(Modifier.fillMaxSize().background(MusicTheme.colors.background)) { content() }
            }
        }
        try {
            val image = scene.render()
            val data = image.encodeToData(EncodedImageFormat.PNG)!!
            outDir?.let { File(it, "$name.png").writeBytes(data.bytes) }
            assertTrue(image.width == 480 && image.height == height)
            assertTrue(distinctColours(image) > 10, "$name rendered as a blank image")
        } finally {
            scene.close()
        }
    }

    private fun distinctColours(image: Image): Int {
        val bitmap = org.jetbrains.skia.Bitmap.makeFromImage(image)
        val seen = HashSet<Int>()
        for (y in 0 until bitmap.height step 7) for (x in 0 until bitmap.width step 5) seen += bitmap.getColor(x, y)
        return seen.size
    }

    private fun screen(connection: SyncConnectionInfo?, status: SyncStatus = SyncStatus(), host: (@Composable () -> Unit)? = null): @Composable () -> Unit = {
        SyncScreen(onBack = {}, hostSection = host, viewModel = SyncViewModel(ScreenFakeController(connection, status), AppPreferences(MemoryPrefs())))
    }

    @Test
    fun notConnected() = render("sync-not-connected", content = screen(connection = null))

    @Test
    fun connectedAndUpToDate() = render(
        "sync-connected",
        content = screen(
            SyncConnectionInfo("Home server", SyncHostKind.RELAY),
            SyncStatus(lastSuccessAt = System.currentTimeMillis() - 3 * 60_000),
        ),
    )

    @Test
    fun connectedButHostIsAsleep() = render(
        "sync-offline",
        content = screen(
            SyncConnectionInfo("Fedora desktop", SyncHostKind.PC),
            SyncStatus(lastSuccessAt = System.currentTimeMillis() - 5 * 3_600_000, problem = SyncProblem.Offline("Can't reach Fedora desktop right now"), waitingForAudio = 12),
        ),
    )

    @Test
    fun clockIsOff() = render(
        "sync-clock-off",
        content = screen(
            SyncConnectionInfo("Home server", SyncHostKind.RELAY),
            SyncStatus(lastSuccessAt = System.currentTimeMillis() - 60_000, clockSkewMs = -47 * 60_000L),
        ),
    )

    @Test
    fun deviceWasRemoved() = render(
        "sync-revoked",
        content = screen(SyncConnectionInfo("Home server", SyncHostKind.RELAY), SyncStatus(problem = SyncProblem.Revoked)),
    )

    @Test
    fun syncing() = render(
        "sync-running",
        content = screen(SyncConnectionInfo("Home server", SyncHostKind.RELAY), SyncStatus(running = true, phase = "Downloading songs")),
    )

    @Test
    fun hostingWithAPairingCode() {
        val link = "musicapp://pair?v=1&hub=0b9f6c1e-2f58-4f6e-9f43-6a1c1f9a7e10&fp=Jk3Yq0m4n0v8x2aH2m7eP0kQ9n1o4t6y8u0i2o4p6a8&t=Zk8dHq2LmN4pR6sT8vW0xY2zA4cE6gI8&a=192.168.1.20:8443&a=fedora.tail1234.ts.net:8443&n=Fedora%20desktop&k=pc"
        val state = HostState(
            enabled = true,
            running = true,
            port = 8443,
            addresses = listOf("fedora.tail1234.ts.net:8443", "100.101.102.103:8443", "192.168.1.20:8443"),
            devices = listOf(
                PairedDevice("a", "Fedora desktop", "linux", System.currentTimeMillis(), isThisComputer = true),
                PairedDevice("b", "Pixel 8", "android", System.currentTimeMillis() - 60_000, isThisComputer = false),
            ),
            offer = PairingOffer(link, QrCode.encode(link), System.currentTimeMillis() + 9 * 60_000, token = "t"),
        )
        render("sync-host-code", height = 1700) {
            Box(Modifier.fillMaxSize().verticalScroll(rememberScrollState()).padding(16.dp)) {
                Box(Modifier.fillMaxWidth()) { SyncHostContent(state, {}, {}, {}, {}) }
            }
        }
    }

    /** The drawn QR code, read back with an independent decoder: a phone camera would have to do the same. */
    @Test
    fun thePairingQrCodeCanBeScanned() {
        val link = "musicapp://pair?v=1&hub=0b9f6c1e-2f58-4f6e-9f43-6a1c1f9a7e10&fp=Jk3Yq0m4n0v8x2aH2m7eP0kQ9n1o4t6y8u0i2o4p6a8&t=Zk8dHq2LmN4pR6sT8vW0xY2zA4cE6gI8&a=192.168.1.20:8443&a=fedora.tail1234.ts.net:8443&n=Fedora%20desktop&k=pc"
        val qr = QrCode.encode(link)
        for ((widthDp, density) in listOf(320 to 1f, 280 to 1f, 240 to 1f, 200 to 2.6f)) {
            val scene = ImageComposeScene(width = 800, height = 800, density = Density(density)) {
                MusicAppTheme(accent = AccentOption.fromName(null)) {
                    Box(Modifier.fillMaxSize().background(MusicTheme.colors.background)) {
                        QrCodeImage(qr.size, { x, y -> qr[x, y] }, "QR", Modifier.width(widthDp.dp))
                    }
                }
            }
            try {
                val bitmap = org.jetbrains.skia.Bitmap.makeFromImage(scene.render())
                val pixels = IntArray(bitmap.width * bitmap.height) { bitmap.getColor(it % bitmap.width, it / bitmap.width) }
                val source = com.google.zxing.RGBLuminanceSource(bitmap.width, bitmap.height, pixels)
                outDir?.let { File(it, "qr-$widthDp.png").writeBytes(org.jetbrains.skia.Image.makeFromBitmap(bitmap).encodeToData(EncodedImageFormat.PNG)!!.bytes) }
                val decoded = try {
                    com.google.zxing.qrcode.QRCodeReader().decode(com.google.zxing.BinaryBitmap(com.google.zxing.common.HybridBinarizer(source)))
                } catch (e: Exception) {
                    throw AssertionError("QR drawn at $widthDp dp at density $density could not be decoded: ${e::class.simpleName}", e)
                }
                kotlin.test.assertEquals(link, decoded.text, "QR drawn at $widthDp dp, density $density")
            } finally {
                scene.close()
            }
        }
    }

    @Test
    fun hostingIsOff() = render("sync-host-off", height = 300) {
        Box(Modifier.padding(16.dp)) { SyncHostContent(HostState(), {}, {}, {}, {}) }
    }

    @Test
    fun hostingFailedToStart() = render("sync-host-error", height = 400) {
        Box(Modifier.padding(16.dp)) {
            SyncHostContent(HostState(enabled = true, error = "Another program is already using this computer's sync port (8443). Close it, then try again."), {}, {}, {}, {})
        }
    }
}
