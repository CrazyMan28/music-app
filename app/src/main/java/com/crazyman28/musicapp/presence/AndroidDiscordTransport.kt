package com.crazyman28.musicapp.presence

import android.util.Log
import java.util.concurrent.Executors
import kotlin.coroutines.resume
import kotlinx.coroutines.CoroutineDispatcher
import kotlinx.coroutines.CoroutineScope
import kotlinx.coroutines.Job
import kotlinx.coroutines.SupervisorJob
import kotlinx.coroutines.TimeoutCancellationException
import kotlinx.coroutines.asCoroutineDispatcher
import kotlinx.coroutines.delay
import kotlinx.coroutines.flow.MutableStateFlow
import kotlinx.coroutines.flow.StateFlow
import kotlinx.coroutines.flow.asStateFlow
import kotlinx.coroutines.flow.first
import kotlinx.coroutines.isActive
import kotlinx.coroutines.launch
import kotlinx.coroutines.runBlocking
import kotlinx.coroutines.suspendCancellableCoroutine
import kotlinx.coroutines.withContext
import kotlinx.coroutines.withTimeout
import kotlinx.coroutines.withTimeoutOrNull

/**
 * Discord Rich Presence on Android through Discord's Social SDK: the user signs in once with their
 * Discord account (the Discord app, or a browser), and the SDK then shows "Listening to ..." on their
 * profile from this phone.
 *
 * The sign-in is OAuth with PKCE as a public client, so no client secret exists anywhere in the app.
 * The refresh token is kept encrypted in [tokens] and never leaves the device. Every SDK call runs on
 * one dedicated thread ([sdkDispatcher]), which also pumps the SDK's callbacks while it is in use.
 *
 * When [bridge] is null (a build without the SDK) or [applicationId] is blank, [status] says so and
 * every call does nothing.
 */
class AndroidDiscordTransport internal constructor(
    applicationId: String,
    private val bridge: DiscordBridge?,
    private val tokens: DiscordTokenStore,
    private val sdkDispatcher: CoroutineDispatcher,
    private val now: () -> Long = System::currentTimeMillis,
    private val pumpIntervalMs: Long = 100,
    private val signInTimeoutMs: Long = 5 * 60_000L,
    private val requestTimeoutMs: Long = 30_000L,
) : DiscordPresenceTransport {

    constructor(applicationId: String, bridge: DiscordBridge?, tokens: DiscordTokenStore) : this(
        applicationId,
        bridge,
        tokens,
        Executors.newSingleThreadExecutor { Thread(it, "discord-sdk").apply { isDaemon = true } }.asCoroutineDispatcher(),
    )

    private val appId: Long? = applicationId.trim().toLongOrNull()?.takeIf { it > 0 }

    private val _status = MutableStateFlow(
        when {
            appId == null -> DiscordStatus.NotConfigured
            bridge == null -> DiscordStatus.Unavailable("This build of MusicApp doesn't include Discord's SDK, so it can't share to Discord on Android.")
            else -> DiscordStatus.Disconnected
        },
    )
    override val status: StateFlow<DiscordStatus> = _status.asStateFlow()

    override val connectSignsIn: Boolean = true

    private val scope = CoroutineScope(SupervisorJob() + sdkDispatcher)

    /** SDK client state, only touched on [sdkDispatcher]. */
    private var started = false
    private var pump: Job? = null
    private var wanted = false
    private val sdkStatus = MutableStateFlow(DiscordBridge.Status.DISCONNECTED)
    private var lastError: String? = null

    override suspend fun connect(interactive: Boolean) {
        val bridge = bridge ?: return
        val appId = appId ?: return
        withContext(sdkDispatcher) {
            if (wanted && sdkStatus.value == DiscordBridge.Status.READY) return@withContext
            ensureStarted(bridge, appId)
            wanted = true
            _status.value = DiscordStatus.Connecting

            val signedIn = signIn(bridge, appId, interactive) ?: return@withContext
            val tokenAccepted = request<Unit>(requestTimeoutMs) { bridge.updateToken(signedIn.accessToken, it) }
            if (tokenAccepted.isFailure) {
                fail("Discord didn't accept the sign-in (${tokenAccepted.reason()}). Press Connect to sign in again.", forgetSignIn = true)
                return@withContext
            }
            bridge.connect()
            val ready = withTimeoutOrNull(requestTimeoutMs) { sdkStatus.first { it == DiscordBridge.Status.READY } }
            if (ready == null && wanted) {
                fail("Couldn't reach Discord${lastError?.let { " ($it)" } ?: ""}. Check your connection and press Connect.")
            }
        }
    }

    override suspend fun setActivity(activity: ListeningActivity) {
        val bridge = bridge ?: return
        withContext(sdkDispatcher) {
            if (!started || sdkStatus.value != DiscordBridge.Status.READY) return@withContext
            val result = request<Unit>(requestTimeoutMs) { bridge.updateRichPresence(activity, it) }
            result.exceptionOrNull()?.let { Log.w(TAG, "Discord didn't take the activity: ${it.message}") }
        }
    }

    override suspend fun clearActivity() {
        val bridge = bridge ?: return
        withContext(sdkDispatcher) {
            if (started && sdkStatus.value == DiscordBridge.Status.READY) bridge.clearRichPresence()
        }
    }

    override suspend fun stop() {
        val bridge = bridge ?: return
        withContext(sdkDispatcher) { close(bridge) }
    }

    override suspend fun unlink() {
        stop()
        withContext(sdkDispatcher) { tokens.clear() }
    }

    override fun shutdown() {
        val bridge = bridge ?: return
        // Best effort and bounded: the app is going away and must not hang on Discord.
        runCatching {
            runBlocking { withTimeoutOrNull(SHUTDOWN_TIMEOUT_MS) { withContext(sdkDispatcher) { close(bridge) } } }
        }.onFailure { Log.w(TAG, "Discord shutdown failed", it) }
        scope.coroutineContext[Job]?.cancel()
    }

    /** Returns usable tokens, refreshing or signing in as needed; null (with [status] set) if there are none. */
    private suspend fun signIn(bridge: DiscordBridge, appId: Long, interactive: Boolean): DiscordTokens? {
        tokens.load()?.let { stored ->
            if (stored.expiresAtMs - REFRESH_MARGIN_MS > now()) return stored
            val refreshed = request(requestTimeoutMs) { bridge.refreshToken(appId, stored.refreshToken, it) }
            refreshed.getOrNull()?.let { tokens.save(it); return it }
            Log.w(TAG, "Discord token refresh failed: ${refreshed.reason()}")
            tokens.clear()
        }
        if (!interactive) {
            fail("Your Discord sign-in has expired. Press Connect to sign in again.")
            return null
        }
        val code = request(signInTimeoutMs) { bridge.authorize(it) }.getOrElse {
            fail("Discord sign-in didn't finish (${it.message ?: "cancelled"}).")
            return null
        }
        val fresh = request(requestTimeoutMs) { bridge.exchangeCode(appId, code, it) }.getOrElse {
            fail("Discord sign-in didn't finish (${it.message ?: "no answer"}).")
            return null
        }
        tokens.save(fresh)
        return fresh
    }

    private fun ensureStarted(bridge: DiscordBridge, appId: Long) {
        if (started) return
        bridge.start(appId) { status, error -> onSdkStatus(status, error) }
        started = true
        pump = scope.launch {
            while (isActive) {
                try {
                    bridge.runCallbacks()
                } catch (e: Exception) {
                    Log.w(TAG, "Discord callbacks failed", e)
                }
                delay(pumpIntervalMs)
            }
        }
    }

    /** Called on [sdkDispatcher], from inside runCallbacks. */
    private fun onSdkStatus(status: Int, error: String?) {
        sdkStatus.value = status
        if (!error.isNullOrBlank()) lastError = error
        if (!wanted) return
        _status.value = when (status) {
            DiscordBridge.Status.READY -> DiscordStatus.Connected(runCatching { bridge?.currentUserName() }.getOrNull())
            DiscordBridge.Status.DISCONNECTED ->
                DiscordStatus.Problem("Lost the connection to Discord${error?.takeIf { it.isNotBlank() }?.let { " ($it)" } ?: ""}. It will reconnect when you press Connect.")
            else -> DiscordStatus.Connecting
        }
    }

    private fun close(bridge: DiscordBridge) {
        wanted = false
        if (started) {
            runCatching {
                if (sdkStatus.value == DiscordBridge.Status.READY) bridge.clearRichPresence()
                bridge.disconnect()
                bridge.release()
            }.onFailure { Log.w(TAG, "Closing Discord failed", it) }
        }
        pump?.cancel()
        pump = null
        started = false
        sdkStatus.value = DiscordBridge.Status.DISCONNECTED
        if (_status.value !is DiscordStatus.Unavailable && _status.value != DiscordStatus.NotConfigured) {
            _status.value = DiscordStatus.Disconnected
        }
    }

    private fun fail(message: String, forgetSignIn: Boolean = false) {
        if (forgetSignIn) tokens.clear()
        bridge?.let(::close)
        _status.value = DiscordStatus.Problem(message)
    }

    /** Runs one callback-style SDK call; its callback arrives during a later runCallbacks on this thread. */
    private suspend fun <T> request(timeoutMs: Long, call: ((Result<T>) -> Unit) -> Unit): Result<T> = try {
        withTimeout(timeoutMs) {
            suspendCancellableCoroutine { cont ->
                try {
                    call { result -> if (cont.isActive) cont.resume(result) }
                } catch (e: Exception) {
                    if (cont.isActive) cont.resume(Result.failure(e))
                }
            }
        }
    } catch (e: TimeoutCancellationException) {
        Result.failure(DiscordBridgeException("timed out"))
    }

    private fun Result<*>.reason(): String = exceptionOrNull()?.message ?: "unknown error"

    private companion object {
        const val TAG = "DiscordPresence"
        const val REFRESH_MARGIN_MS = 60_000L
        const val SHUTDOWN_TIMEOUT_MS = 1_000L
    }
}
