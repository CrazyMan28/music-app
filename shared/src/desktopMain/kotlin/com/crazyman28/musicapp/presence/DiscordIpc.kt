package com.crazyman28.musicapp.presence

import java.io.Closeable
import java.io.EOFException
import java.io.File
import java.io.IOException
import java.io.RandomAccessFile
import java.net.StandardProtocolFamily
import java.net.UnixDomainSocketAddress
import java.nio.ByteBuffer
import java.nio.ByteOrder
import java.nio.channels.SocketChannel

/**
 * Discord's local RPC transport (https://docs.discord.com/developers/topics/rpc): the desktop
 * client listens on `discord-ipc-0..9`, a named pipe on Windows and a Unix socket elsewhere. Every
 * message is a frame: opcode and payload length as little-endian 32-bit integers, then UTF-8 JSON.
 */
internal object DiscordIpcFrames {
    const val OP_HANDSHAKE = 0
    const val OP_FRAME = 1
    const val OP_CLOSE = 2
    const val OP_PING = 3
    const val OP_PONG = 4

    /** Discord's own payloads are small; anything this large is a corrupt stream, not a message. */
    const val MAX_PAYLOAD = 64 * 1024

    data class Frame(val opcode: Int, val json: String)

    fun encode(opcode: Int, json: String): ByteArray {
        val payload = json.toByteArray(Charsets.UTF_8)
        return ByteBuffer.allocate(8 + payload.size).order(ByteOrder.LITTLE_ENDIAN)
            .putInt(opcode).putInt(payload.size).put(payload).array()
    }

    fun read(channel: IpcChannel): Frame {
        val header = ByteBuffer.wrap(channel.readFully(8)).order(ByteOrder.LITTLE_ENDIAN)
        val opcode = header.int
        val length = header.int
        if (length < 0 || length > MAX_PAYLOAD) throw IOException("Bad Discord IPC frame length $length")
        return Frame(opcode, String(channel.readFully(length), Charsets.UTF_8))
    }
}

/** A connected, blocking byte stream to the Discord client. */
internal interface IpcChannel : Closeable {
    fun write(bytes: ByteArray)

    /** Blocks until exactly [count] bytes arrived; throws [EOFException] when Discord hung up. */
    fun readFully(count: Int): ByteArray
}

/** Opens a channel to the running Discord client, or returns null when none is listening. */
internal fun interface IpcConnector {
    fun open(): IpcChannel?
}

/** Finds Discord the way its documentation says: discord-ipc-0..9 in the platform's location. */
internal class SystemIpcConnector(
    private val osName: String = System.getProperty("os.name").orEmpty(),
    private val env: (String) -> String? = System::getenv,
) : IpcConnector {
    override fun open(): IpcChannel? {
        for (candidate in candidates()) {
            val channel = runCatching { connect(candidate) }.getOrNull()
            if (channel != null) return channel
        }
        return null
    }

    internal fun candidates(): List<String> {
        val slots = 0..9
        if (osName.startsWith("Windows", ignoreCase = true)) return slots.map { "\\\\.\\pipe\\discord-ipc-$it" }
        val bases = listOf("XDG_RUNTIME_DIR", "TMPDIR", "TMP", "TEMP").mapNotNull { env(it)?.takeIf(String::isNotBlank) } + "/tmp"
        // Flatpak and Snap builds of Discord put the socket in a per-app subdirectory.
        val dirs = bases.distinct().flatMap { listOf(it, "$it/app/com.discordapp.Discord", "$it/snap.discord") }
        return slots.flatMap { slot -> dirs.map { "$it/discord-ipc-$slot" } }
    }

    private fun connect(path: String): IpcChannel? =
        if (osName.startsWith("Windows", ignoreCase = true)) {
            PipeChannel(RandomAccessFile(path, "rw"))
        } else if (File(path).exists()) {
            val socket = SocketChannel.open(StandardProtocolFamily.UNIX)
            try {
                socket.connect(UnixDomainSocketAddress.of(path))
                SocketIpcChannel(socket)
            } catch (e: IOException) {
                socket.close()
                null
            }
        } else {
            null
        }
}

/** A Windows named pipe opened as a file. */
private class PipeChannel(private val file: RandomAccessFile) : IpcChannel {
    override fun write(bytes: ByteArray) = file.write(bytes)

    override fun readFully(count: Int): ByteArray = ByteArray(count).also { file.readFully(it) }

    override fun close() = file.close()
}

internal class SocketIpcChannel(private val socket: SocketChannel) : IpcChannel {
    override fun write(bytes: ByteArray) {
        val buffer = ByteBuffer.wrap(bytes)
        while (buffer.hasRemaining()) socket.write(buffer)
    }

    override fun readFully(count: Int): ByteArray {
        val buffer = ByteBuffer.allocate(count)
        while (buffer.hasRemaining()) {
            if (socket.read(buffer) < 0) throw EOFException("Discord closed the connection")
        }
        return buffer.array()
    }

    override fun close() = socket.close()
}
