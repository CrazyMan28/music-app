package com.crazyman28.musicapp.presence

import android.app.Application
import java.util.concurrent.Executors
import kotlinx.coroutines.ExecutorCoroutineDispatcher
import kotlinx.coroutines.asCoroutineDispatcher
import kotlinx.coroutines.flow.first
import kotlinx.coroutines.runBlocking
import kotlinx.coroutines.withTimeout
import org.junit.After
import org.junit.Assert.assertEquals
import org.junit.Assert.assertNull
import org.junit.Assert.assertTrue
import org.junit.Test
import org.junit.runner.RunWith
import org.robolectric.RobolectricTestRunner
import org.robolectric.annotation.Config

/** Robolectric only for android.util.Log; the transport itself is plain Kotlin over [DiscordBridge]. */
@RunWith(RobolectricTestRunner::class)
@Config(sdk = [35], application = Application::class)
class AndroidDiscordTransportTest {

    private val dispatcher: ExecutorCoroutineDispatcher =
        Executors.newSingleThreadExecutor { Thread(it, "test-discord-sdk") }.asCoroutineDispatcher()

    @After
    fun tearDown() = dispatcher.close()

    private val now = 1_000_000L
    private val activity = ListeningActivity(1, "Song", "by Artist", null, false, now, now + 180_000)

    private fun transport(
        bridge: FakeBridge? = FakeBridge(),
        tokens: MemoryTokens = MemoryTokens(),
        appId: String = "1584451436337696870",
        retryMs: Long = 200,
    ) = AndroidDiscordTransport(appId, bridge, tokens, dispatcher, now = { now }, pumpIntervalMs = 5, signInTimeoutMs = 2_000, requestTimeoutMs = 2_000, retryMs = retryMs)

    @Test
    fun `without the SDK it says so and does nothing`() = runBlocking {
        val t = transport(bridge = null)
        t.connect(interactive = true)
        t.setActivity(activity)
        t.shutdown()
        assertTrue(t.status.value is DiscordStatus.Unavailable)
    }

    @Test
    fun `without an App ID it is not configured`() = runBlocking {
        val bridge = FakeBridge()
        val t = transport(bridge = bridge, appId = "")
        t.connect(interactive = true)
        assertEquals(DiscordStatus.NotConfigured, t.status.value)
        assertTrue(bridge.calls.isEmpty())
    }

    @Test
    fun `first connect signs in, stores the tokens and shows the user`() = runBlocking {
        val bridge = FakeBridge()
        val tokens = MemoryTokens()
        val t = transport(bridge, tokens)

        t.connect(interactive = true)

        assertEquals(DiscordStatus.Connected("Hans"), t.status.value)
        assertEquals(listOf("start", "authorize", "exchange", "updateToken:access-1", "connect"), bridge.calls)
        assertEquals("refresh-1", tokens.stored?.refreshToken)
        assertEquals(now + 3_600_000, tokens.stored?.expiresAtMs)
    }

    @Test
    fun `a stored sign-in reconnects silently, and an expired one is refreshed`() = runBlocking {
        val bridge = FakeBridge()
        val tokens = MemoryTokens(DiscordTokens("old", "refresh-0", expiresAtMs = now - 1))
        val t = transport(bridge, tokens)

        t.connect(interactive = false)

        assertEquals(listOf("start", "refresh:refresh-0", "updateToken:access-1", "connect"), bridge.calls)
        assertTrue(t.status.value is DiscordStatus.Connected)
        assertEquals("access-1", tokens.stored?.accessToken)
    }

    @Test
    fun `at app start with no usable sign-in it never opens a sign-in by itself`() = runBlocking {
        val bridge = FakeBridge(refreshFails = true)
        val tokens = MemoryTokens(DiscordTokens("old", "bad", expiresAtMs = now - 1))
        val t = transport(bridge, tokens)

        t.connect(interactive = false)

        assertTrue("authorize" !in bridge.calls)
        assertTrue(t.status.value is DiscordStatus.Problem)
        assertNull(tokens.stored)
    }

    @Test
    fun `being offline keeps the sign-in and reconnects by itself later`() = runBlocking {
        val bridge = FakeBridge(refreshOffline = true)
        val tokens = MemoryTokens(DiscordTokens("old", "refresh-0", expiresAtMs = now - 1))
        val t = transport(bridge, tokens)

        t.connect(interactive = false)
        assertTrue(t.status.value is DiscordStatus.Problem)
        assertEquals("refresh-0", tokens.stored?.refreshToken)

        bridge.refreshOffline = false // back online
        withTimeout(3_000) { t.status.first { it is DiscordStatus.Connected } }
        assertTrue("authorize" !in bridge.calls)
    }

    @Test
    fun `a dropped connection reconnects by itself`() = runBlocking {
        val bridge = FakeBridge()
        val t = transport(bridge)
        t.connect(interactive = true)

        bridge.emitStatus(DiscordBridge.Status.DISCONNECTED, "Network")

        withTimeout(3_000) { t.status.first { it is DiscordStatus.Connected } }
        assertEquals(2, bridge.calls.count { it == "connect" })
    }

    @Test
    fun `a cancelled sign-in is a problem, not a crash`() = runBlocking {
        val t = transport(FakeBridge(authorizeFails = true))
        t.connect(interactive = true)
        val status = t.status.value
        assertTrue(status is DiscordStatus.Problem && "sign-in" in status.message)
    }

    @Test
    fun `activity is sent only while ready, and clear and unlink do what they say`() = runBlocking {
        val bridge = FakeBridge()
        val tokens = MemoryTokens()
        val t = transport(bridge, tokens)

        t.setActivity(activity) // not connected yet: dropped
        assertTrue(bridge.presences.isEmpty())

        t.connect(interactive = true)
        t.setActivity(activity)
        assertEquals(listOf(activity), bridge.presences)

        t.clearActivity()
        assertEquals(1, bridge.clears)

        t.unlink()
        assertEquals(DiscordStatus.Disconnected, t.status.value)
        assertTrue("disconnect" in bridge.calls && "release" in bridge.calls)
        assertNull(tokens.stored)
    }

    @Test
    fun `losing the connection is reported`() = runBlocking {
        val bridge = FakeBridge()
        val t = transport(bridge, retryMs = 60_000)
        t.connect(interactive = true)

        bridge.emitStatus(DiscordBridge.Status.DISCONNECTED, "Network")

        val status = t.status.value
        assertTrue(status is DiscordStatus.Problem && "Network" in status.message)
    }

    @Test
    fun `shutdown clears and closes within a bound`() {
        val bridge = FakeBridge()
        val t = transport(bridge)
        runBlocking { t.connect(interactive = true) }

        t.shutdown()

        assertEquals(1, bridge.clears)
        assertTrue("release" in bridge.calls)
    }

    /** Answers like the SDK: callbacks only arrive from inside [runCallbacks]. */
    private class FakeBridge(
        private val authorizeFails: Boolean = false,
        private val refreshFails: Boolean = false,
        var refreshOffline: Boolean = false,
    ) : DiscordBridge {
        val calls = mutableListOf<String>()
        val presences = mutableListOf<ListeningActivity>()
        var clears = 0
        private var onStatus: ((Int, String?) -> Unit)? = null
        private val queued = ArrayDeque<() -> Unit>()
        private var tokenNumber = 0

        fun emitStatus(status: Int, error: String?) {
            synchronized(queued) { queued += { onStatus?.invoke(status, error) } }
            Thread.sleep(100) // let the pump deliver it
        }

        private fun later(block: () -> Unit) = synchronized(queued) { queued += block }

        override fun start(applicationId: Long, onStatus: (status: Int, error: String?) -> Unit) {
            calls += "start"
            this.onStatus = onStatus
        }

        override fun runCallbacks() {
            val ready = synchronized(queued) { queued.toList().also { queued.clear() } }
            ready.forEach { it() }
        }

        override fun authorize(done: (Result<AuthorizationCode>) -> Unit) {
            calls += "authorize"
            later {
                done(
                    if (authorizeFails) Result.failure(DiscordBridgeException("cancelled"))
                    else Result.success(AuthorizationCode("code", "discord-1:/authorize/callback", "verifier")),
                )
            }
        }

        override fun exchangeCode(applicationId: Long, code: AuthorizationCode, done: (Result<DiscordTokens>) -> Unit) {
            calls += "exchange"
            later { done(Result.success(nextTokens())) }
        }

        override fun refreshToken(applicationId: Long, refreshToken: String, done: (Result<DiscordTokens>) -> Unit) {
            calls += "refresh:$refreshToken"
            later {
                done(
                    when {
                        refreshOffline -> Result.failure(DiscordBridgeException("network", retryable = true))
                        refreshFails -> Result.failure(DiscordBridgeException("invalid_grant"))
                        else -> Result.success(nextTokens())
                    },
                )
            }
        }

        private fun nextTokens(): DiscordTokens {
            tokenNumber++
            return DiscordTokens("access-$tokenNumber", "refresh-$tokenNumber", 1_000_000L + 3_600_000)
        }

        override fun updateToken(accessToken: String, done: (Result<Unit>) -> Unit) {
            calls += "updateToken:$accessToken"
            later { done(Result.success(Unit)) }
        }

        override fun connect() {
            calls += "connect"
            later { onStatus?.invoke(DiscordBridge.Status.CONNECTING, null) }
            later { onStatus?.invoke(DiscordBridge.Status.READY, null) }
        }

        override fun disconnect() {
            calls += "disconnect"
        }

        override fun currentUserName(): String = "Hans"

        override fun updateRichPresence(activity: ListeningActivity, done: (Result<Unit>) -> Unit) {
            presences += activity
            later { done(Result.success(Unit)) }
        }

        override fun clearRichPresence() {
            clears++
        }

        override fun release() {
            calls += "release"
        }
    }

    private class MemoryTokens(var stored: DiscordTokens? = null) : DiscordTokenStore {
        override fun load() = stored
        override fun save(tokens: DiscordTokens) {
            stored = tokens
        }
        override fun clear() {
            stored = null
        }
    }
}
