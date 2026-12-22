package com.crazyman28.musicapp.presence

import com.crazyman28.musicapp.util.logError
import kotlinx.coroutines.CoroutineScope
import kotlinx.coroutines.ExecutorCoroutineDispatcher
import kotlinx.coroutines.Job
import kotlinx.coroutines.SupervisorJob
import kotlinx.coroutines.asCoroutineDispatcher
import kotlinx.coroutines.delay
import kotlinx.coroutines.flow.MutableStateFlow
import kotlinx.coroutines.flow.StateFlow
import kotlinx.coroutines.flow.asStateFlow
import kotlinx.coroutines.isActive
import kotlinx.coroutines.launch
import kotlinx.coroutines.withContext
import kotlinx.serialization.json.Json
import kotlinx.serialization.json.JsonObject
import kotlinx.serialization.json.addJsonObject
import kotlinx.serialization.json.buildJsonObject
import kotlinx.serialization.json.contentOrNull
import kotlinx.serialization.json.jsonObject
import kotlinx.serialization.json.jsonPrimitive
import kotlinx.serialization.json.put
import kotlinx.serialization.json.putJsonArray
import kotlinx.serialization.json.putJsonObject
import java.io.IOException
import java.util.UUID
import java.util.concurrent.CountDownLatch
import java.util.concurrent.Executors
import java.util.concurrent.ScheduledExecutorService
import java.util.concurrent.TimeUnit

/**
 * Rich Presence through the Discord desktop client's local IPC socket - the official RPC transport
 * Discord's own SDKs use for "presence without sign-in" on desktop. Nothing to install: if Discord
 * is running on this computer it shows "Listening to <song>"; if not, this keeps quietly retrying.
 *
 * All socket work happens on one dedicated thread, one request at a time (a Windows named pipe
 * cannot be read and written concurrently). Discord answers every command; a watchdog closes the
 * socket if it ever stops answering, so a hung Discord costs a reconnect, never a stalled caller.
 */
class DiscordIpcTransport internal constructor(
    private val appId: String,
    private val connector: IpcConnector,
    private val retryMs: Long,
    private val timeoutMs: Long,
    private val pid: Long,
) : DiscordPresenceTransport {

    constructor(appId: String) : this(appId, SystemIpcConnector(), retryMs = 15_000L, timeoutMs = 5_000L, pid = ProcessHandle.current().pid())

    private val _status = MutableStateFlow(if (appId.isBlank()) DiscordStatus.NotConfigured else DiscordStatus.Disconnected)
    override val status: StateFlow<DiscordStatus> = _status.asStateFlow()
    override val connectSignsIn: Boolean = false

    private val io: ExecutorCoroutineDispatcher = Executors.newSingleThreadExecutor { r ->
        Thread(r, "discord-ipc").apply { isDaemon = true }
    }.asCoroutineDispatcher()
    private val watchdog: ScheduledExecutorService = Executors.newSingleThreadScheduledExecutor { r ->
        Thread(r, "discord-ipc-watchdog").apply { isDaemon = true }
    }
    private val scope = CoroutineScope(SupervisorJob() + io)

    // Only touched on the io thread.
    @Volatile private var channel: IpcChannel? = null
    private var wanted = false
    private var keeper: Job? = null

    override suspend fun connect(interactive: Boolean) {
        if (appId.isBlank()) return
        withContext(io) {
            wanted = true
            if (keeper?.isActive == true) return@withContext
            keeper = scope.launch {
                while (isActive && wanted) {
                    if (channel == null) open()
                    delay(retryMs)
                }
            }
        }
    }

    override suspend fun setActivity(activity: ListeningActivity) {
        withContext(io) { request(setActivityPayload(activity)) }
    }

    override suspend fun clearActivity() {
        withContext(io) { request(clearPayload()) }
    }

    override suspend fun stop() {
        withContext(io) { stopNow() }
    }

    private fun stopNow() {
        wanted = false
        keeper?.cancel()
        keeper = null
        drop()
        if (appId.isNotBlank()) _status.value = DiscordStatus.Disconnected
    }

    /** There is no account link on desktop: unlinking just stops using the Discord app. */
    override suspend fun unlink() = stop()

    /**
     * Called on the UI thread as the window closes, so it waits at most [SHUTDOWN_WAIT_MS] and never
     * for the io thread itself: if that thread is stuck on a hung Discord, the socket is closed under it
     * and the app exits anyway (Discord also clears presence once our process is gone).
     */
    override fun shutdown() {
        val done = CountDownLatch(1)
        scope.launch {
            try {
                request(clearPayload())
                stopNow()
            } finally {
                done.countDown()
            }
        }
        if (!done.await(SHUTDOWN_WAIT_MS, TimeUnit.MILLISECONDS)) {
            channel?.let { runCatching { it.close() } }
        }
    }

    private fun open() {
        if (_status.value !is DiscordStatus.Problem) _status.value = DiscordStatus.Connecting
        val ch = runCatching { connector.open() }.getOrNull()
        if (ch == null) {
            _status.value = DiscordStatus.Problem("Discord isn't running on this computer. Open Discord and this connects by itself.")
            return
        }
        try {
            ch.write(DiscordIpcFrames.encode(DiscordIpcFrames.OP_HANDSHAKE, buildJsonObject { put("v", 1); put("client_id", appId) }.toString()))
            val frame = guardedRead(ch)
            val body = parse(frame.json)
            when {
                frame.opcode == DiscordIpcFrames.OP_CLOSE -> {
                    ch.close()
                    val message = body?.get("message")?.jsonPrimitive?.contentOrNull ?: "unknown reason"
                    _status.value = DiscordStatus.Problem("Discord refused the connection ($message). Check the App ID in docs/discord-setup.md.")
                }
                body?.get("evt")?.jsonPrimitive?.contentOrNull == "READY" -> {
                    channel = ch
                    _status.value = DiscordStatus.Connected(userName(body))
                }
                else -> {
                    ch.close()
                    _status.value = DiscordStatus.Problem("Discord answered in a way this app doesn't understand.")
                }
            }
        } catch (e: IOException) {
            runCatching { ch.close() }
            logError(TAG, "Discord handshake failed", e)
            _status.value = DiscordStatus.Problem("Couldn't talk to Discord. Retrying…")
        }
    }

    /** Sends one command and waits for its answer. Not connected means there is nothing to update. */
    private fun request(payload: JsonObject) {
        val ch = channel ?: return
        val nonce = payload["nonce"]?.jsonPrimitive?.contentOrNull
        try {
            ch.write(DiscordIpcFrames.encode(DiscordIpcFrames.OP_FRAME, payload.toString()))
            repeat(MAX_FRAMES_PER_REPLY) {
                val frame = guardedRead(ch)
                when (frame.opcode) {
                    DiscordIpcFrames.OP_PING -> ch.write(DiscordIpcFrames.encode(DiscordIpcFrames.OP_PONG, frame.json))
                    DiscordIpcFrames.OP_CLOSE -> throw IOException("Discord closed the connection")
                    DiscordIpcFrames.OP_FRAME -> {
                        val body = parse(frame.json) ?: return@repeat
                        if (body["nonce"]?.jsonPrimitive?.contentOrNull != nonce) return@repeat
                        if (body["evt"]?.jsonPrimitive?.contentOrNull == "ERROR") {
                            val message = (body["data"] as? JsonObject)?.get("message")?.jsonPrimitive?.contentOrNull
                            logError(TAG, "Discord rejected the presence update: $message")
                        }
                        return
                    }
                }
            }
        } catch (e: IOException) {
            logError(TAG, "Lost the Discord connection", e)
            drop()
            if (wanted) _status.value = DiscordStatus.Problem("Lost the connection to Discord. Reconnecting…")
        }
    }

    /** Reads one frame; if Discord doesn't answer within [timeoutMs] the socket is closed under the read. */
    private fun guardedRead(ch: IpcChannel): DiscordIpcFrames.Frame {
        val alarm = watchdog.schedule({ runCatching { ch.close() } }, timeoutMs, TimeUnit.MILLISECONDS)
        try {
            return DiscordIpcFrames.read(ch)
        } finally {
            alarm.cancel(false)
        }
    }

    private fun drop() {
        channel?.let { runCatching { it.close() } }
        channel = null
    }

    internal fun setActivityPayload(a: ListeningActivity): JsonObject = buildJsonObject {
        put("cmd", "SET_ACTIVITY")
        putJsonObject("args") {
            put("pid", pid)
            putJsonObject("activity") {
                put("type", ACTIVITY_LISTENING)
                // The member list then reads "Listening to <song>" rather than "Listening to MusicApp".
                put("status_display_type", STATUS_DISPLAY_DETAILS)
                put("details", a.title)
                put("state", a.artist)
                if (a.startedAtMs != null) {
                    putJsonObject("timestamps") {
                        put("start", a.startedAtMs)
                        a.endsAtMs?.let { put("end", it) }
                    }
                }
                putJsonObject("assets") {
                    put("large_image", a.artworkUrl ?: LOGO_ASSET)
                    put("large_text", a.title)
                    if (a.artworkUrl != null) {
                        put("small_image", LOGO_ASSET)
                        put("small_text", "MusicApp")
                    }
                }
                val label = a.buttonLabel
                val url = a.buttonUrl
                if (label != null && url != null) {
                    // Discord shows up to two; anyone looking at the profile can open the song.
                    putJsonArray("buttons") {
                        addJsonObject {
                            put("label", label)
                            put("url", url)
                        }
                    }
                }
                put("instance", false)
            }
        }
        put("nonce", UUID.randomUUID().toString())
    }

    /** SET_ACTIVITY without an activity clears it. */
    internal fun clearPayload(): JsonObject = buildJsonObject {
        put("cmd", "SET_ACTIVITY")
        putJsonObject("args") { put("pid", pid) }
        put("nonce", UUID.randomUUID().toString())
    }

    private fun parse(json: String): JsonObject? = runCatching { Json.parseToJsonElement(json).jsonObject }.getOrNull()

    private fun userName(ready: JsonObject): String? {
        val user = (ready["data"] as? JsonObject)?.get("user") as? JsonObject ?: return null
        return user["global_name"]?.jsonPrimitive?.contentOrNull?.takeIf { it.isNotBlank() }
            ?: user["username"]?.jsonPrimitive?.contentOrNull
    }

    internal companion object {
        const val TAG = "DiscordIpc"
        const val ACTIVITY_LISTENING = 2
        const val STATUS_DISPLAY_DETAILS = 2

        /** The Rich Presence art asset key uploaded in the Developer Portal (docs/discord-setup.md). */
        const val LOGO_ASSET = "musicapp_logo"
        private const val MAX_FRAMES_PER_REPLY = 8
        private const val SHUTDOWN_WAIT_MS = 1_500L
    }
}

/** The desktop transport for this build's Discord application (see gradle.properties `discordAppId`). */
fun desktopDiscordTransport(): DiscordPresenceTransport =
    DiscordIpcTransport(com.crazyman28.musicapp.util.BuildVersion.DISCORD_APP_ID)
