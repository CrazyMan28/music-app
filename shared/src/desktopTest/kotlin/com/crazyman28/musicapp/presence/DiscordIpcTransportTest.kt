package com.crazyman28.musicapp.presence

import kotlinx.coroutines.flow.first
import kotlinx.coroutines.runBlocking
import kotlinx.coroutines.withTimeout
import kotlinx.serialization.json.Json
import kotlinx.serialization.json.JsonObject
import kotlinx.serialization.json.buildJsonObject
import kotlinx.serialization.json.int
import kotlinx.serialization.json.jsonArray
import kotlinx.serialization.json.jsonObject
import kotlinx.serialization.json.jsonPrimitive
import kotlinx.serialization.json.long
import kotlinx.serialization.json.put
import kotlinx.serialization.json.putJsonObject
import java.net.StandardProtocolFamily
import java.net.UnixDomainSocketAddress
import java.nio.channels.ServerSocketChannel
import java.nio.channels.SocketChannel
import java.nio.file.Files
import java.util.concurrent.CopyOnWriteArrayList
import java.util.concurrent.LinkedBlockingQueue
import java.util.concurrent.TimeUnit
import kotlin.concurrent.thread
import kotlin.test.AfterTest
import kotlin.test.Test
import kotlin.test.assertEquals
import kotlin.test.assertFalse
import kotlin.test.assertIs
import kotlin.test.assertNull
import kotlin.test.assertTrue

/**
 * Runs the transport against a fake Discord client listening on a real Unix socket, speaking the
 * documented IPC framing, so the handshake and SET_ACTIVITY payloads are checked end to end.
 */
class DiscordIpcTransportTest {
    private val dir = Files.createTempDirectory("discord-ipc")
    private val socketPath = dir.resolve("discord-ipc-0")
    private val received = LinkedBlockingQueue<JsonObject>()
    private val handshakes = CopyOnWriteArrayList<JsonObject>()
    private var server: ServerSocketChannel? = null

    @AfterTest
    fun cleanUp() {
        server?.close()
        dir.toFile().deleteRecursively()
    }

    private fun startFakeDiscord(rejectWith: String? = null) {
        val srv = ServerSocketChannel.open(StandardProtocolFamily.UNIX).apply { bind(UnixDomainSocketAddress.of(socketPath)) }
        server = srv
        thread(isDaemon = true, name = "fake-discord") {
            while (srv.isOpen) {
                val client = runCatching { srv.accept() }.getOrNull() ?: break
                thread(isDaemon = true) { serve(SocketIpcChannel(client), rejectWith) }
            }
        }
    }

    private fun serve(ch: SocketIpcChannel, rejectWith: String?) = runCatching {
        val hello = DiscordIpcFrames.read(ch)
        assertEquals(DiscordIpcFrames.OP_HANDSHAKE, hello.opcode)
        handshakes += Json.parseToJsonElement(hello.json).jsonObject
        if (rejectWith != null) {
            ch.write(DiscordIpcFrames.encode(DiscordIpcFrames.OP_CLOSE, buildJsonObject { put("code", 4000); put("message", rejectWith) }.toString()))
            ch.close()
            return@runCatching
        }
        val ready = buildJsonObject {
            put("cmd", "DISPATCH")
            put("evt", "READY")
            putJsonObject("data") { putJsonObject("user") { put("username", "tester"); put("global_name", "Tester") } }
        }
        ch.write(DiscordIpcFrames.encode(DiscordIpcFrames.OP_FRAME, ready.toString()))
        while (true) {
            val frame = DiscordIpcFrames.read(ch)
            val body = Json.parseToJsonElement(frame.json).jsonObject
            received += body
            val reply = buildJsonObject { put("cmd", "SET_ACTIVITY"); put("nonce", body["nonce"]!!.jsonPrimitive.content) }
            ch.write(DiscordIpcFrames.encode(DiscordIpcFrames.OP_FRAME, reply.toString()))
        }
    }

    private fun transport(appId: String = "1584451436337696870") = DiscordIpcTransport(
        appId = appId,
        connector = { SocketIpcChannel(SocketChannel.open(UnixDomainSocketAddress.of(socketPath))).takeIf { Files.exists(socketPath) } },
        retryMs = 50L,
        timeoutMs = 2_000L,
        pid = 4242L,
    )

    private val song = ListeningActivity(
        trackKey = 1L, title = "Blinding Lights", artist = "by The Weeknd",
        artworkUrl = "https://i.ytimg.com/vi/abc/hqdefault.jpg", paused = false,
        startedAtMs = 1_700_000_000_000L, endsAtMs = 1_700_000_200_000L,
    )

    @Test
    fun handshakeThenListeningActivityThenClear() = runBlocking {
        startFakeDiscord()
        val t = transport()
        t.connect(interactive = false)
        val connected = withTimeout(5_000) { t.status.first { it is DiscordStatus.Connected } }
        assertEquals("Tester", (connected as DiscordStatus.Connected).userName)
        assertEquals("1584451436337696870", handshakes.single()["client_id"]!!.jsonPrimitive.content)

        t.setActivity(song)
        val set = received.poll(5, TimeUnit.SECONDS)!!
        assertEquals("SET_ACTIVITY", set["cmd"]!!.jsonPrimitive.content)
        val args = set["args"]!!.jsonObject
        assertEquals(4242L, args["pid"]!!.jsonPrimitive.long)
        val activity = args["activity"]!!.jsonObject
        assertEquals(2, activity["type"]!!.jsonPrimitive.int) // Listening
        assertEquals(2, activity["status_display_type"]!!.jsonPrimitive.int)
        assertEquals("Blinding Lights", activity["details"]!!.jsonPrimitive.content)
        assertEquals("by The Weeknd", activity["state"]!!.jsonPrimitive.content)
        assertEquals(1_700_000_000_000L, activity["timestamps"]!!.jsonObject["start"]!!.jsonPrimitive.long)
        assertEquals(1_700_000_200_000L, activity["timestamps"]!!.jsonObject["end"]!!.jsonPrimitive.long)
        assertEquals(song.artworkUrl, activity["assets"]!!.jsonObject["large_image"]!!.jsonPrimitive.content)

        t.setActivity(song.copy(paused = true, startedAtMs = null, endsAtMs = null, artworkUrl = null))
        val paused = received.poll(5, TimeUnit.SECONDS)!!["args"]!!.jsonObject["activity"]!!.jsonObject
        assertNull(paused["timestamps"])
        assertEquals("musicapp_logo", paused["assets"]!!.jsonObject["large_image"]!!.jsonPrimitive.content)

        t.clearActivity()
        val clear = received.poll(5, TimeUnit.SECONDS)!!
        assertFalse("activity" in clear["args"]!!.jsonObject)

        t.stop()
        assertEquals(DiscordStatus.Disconnected, t.status.value)
    }

    @Test
    fun theListenButtonIsSentAsADiscordButton() {
        val t = transport()
        val withButton = song.copy(buttonLabel = "Listen on YouTube Music", buttonUrl = "https://music.youtube.com/watch?v=dQw4w9WgXcQ")
        val activity = t.setActivityPayload(withButton)["args"]!!.jsonObject["activity"]!!.jsonObject
        val button = activity["buttons"]!!.jsonArray.single().jsonObject
        assertEquals("Listen on YouTube Music", button["label"]!!.jsonPrimitive.content)
        assertEquals("https://music.youtube.com/watch?v=dQw4w9WgXcQ", button["url"]!!.jsonPrimitive.content)

        val without = t.setActivityPayload(song)["args"]!!.jsonObject["activity"]!!.jsonObject
        assertNull(without["buttons"])
    }

    @Test
    fun discordNotRunningIsAProblemNotACrash() = runBlocking {
        val t = transport()
        t.connect(interactive = false)
        val status = withTimeout(5_000) { t.status.first { it is DiscordStatus.Problem } }
        assertTrue((status as DiscordStatus.Problem).message.contains("isn't running"))
        t.setActivity(song) // nothing to send to, must simply return
        t.clearActivity()
        t.shutdown()
    }

    @Test
    fun connectsByItselfOnceDiscordStarts() = runBlocking {
        val t = transport()
        t.connect(interactive = false)
        withTimeout(5_000) { t.status.first { it is DiscordStatus.Problem } }
        startFakeDiscord()
        withTimeout(5_000) { t.status.first { it is DiscordStatus.Connected } }
        t.stop()
    }

    @Test
    fun aRejectedAppIdIsReported() = runBlocking {
        startFakeDiscord(rejectWith = "Invalid Client ID")
        val t = transport()
        t.connect(interactive = false)
        val status = withTimeout(5_000) { t.status.first { it is DiscordStatus.Problem && "refused" in it.message } }
        assertIs<DiscordStatus.Problem>(status)
        assertTrue(status.message.contains("Invalid Client ID"))
        t.stop()
    }

    @Test
    fun withoutAnAppIdItIsNotConfiguredAndNeverConnects() = runBlocking {
        startFakeDiscord()
        val t = transport(appId = "")
        assertEquals(DiscordStatus.NotConfigured, t.status.value)
        t.connect(interactive = true)
        assertTrue(handshakes.isEmpty())
        assertEquals(DiscordStatus.NotConfigured, t.status.value)
    }
}
