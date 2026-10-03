package com.crazyman28.musicapp.relay

import com.crazyman28.musicapp.sync.protocol.HubAddress
import com.crazyman28.musicapp.sync.protocol.HubKind
import com.crazyman28.musicapp.sync.protocol.Protocol
import com.crazyman28.musicapp.sync.protocol.QrCode
import java.io.File
import java.io.PrintStream
import java.net.InetAddress
import java.text.SimpleDateFormat
import java.util.Date

/**
 * The `musicapp-relay` command line. Settings come from flags, falling back to environment variables
 * (handy in Docker and systemd), falling back to defaults.
 */
class Cli(
    private val out: PrintStream = System.out,
    private val err: PrintStream = System.err,
    private val env: (String) -> String? = System::getenv,
    private val version: String = Cli::class.java.`package`?.implementationVersion ?: "dev",
) {
    /** Runs [args] and returns the process exit code. [awaitShutdown] is what `serve` blocks on (tests replace it). */
    fun run(args: List<String>, awaitShutdown: (HubHost) -> Unit = { blockUntilKilled(it) }): Int {
        val command = args.firstOrNull()
        if (command == null || command in setOf("help", "--help", "-h")) {
            out.println(USAGE)
            return if (command == null) EXIT_USAGE else EXIT_OK
        }
        if (command in setOf("version", "--version", "-v")) {
            out.println("musicapp-relay $version (sync protocol ${Protocol.VERSION})")
            return EXIT_OK
        }
        val options = try {
            Options.parse(args.drop(1))
        } catch (e: UsageException) {
            err.println("musicapp-relay: ${e.message}")
            err.println("Run 'musicapp-relay help' for usage.")
            return EXIT_USAGE
        }
        return try {
            when (command) {
                "serve" -> serve(options, awaitShutdown)
                "pair" -> pair(options)
                "devices" -> devices(options)
                "revoke" -> revoke(options)
                else -> {
                    err.println("musicapp-relay: unknown command '$command'")
                    err.println("Run 'musicapp-relay help' for usage.")
                    EXIT_USAGE
                }
            }
        } catch (e: UsageException) {
            err.println("musicapp-relay: ${e.message}")
            EXIT_USAGE
        } catch (e: Exception) {
            err.println("musicapp-relay: ${e.message ?: e::class.simpleName}")
            EXIT_FAILURE
        }
    }

    private fun serve(options: Options, awaitShutdown: (HubHost) -> Unit): Int {
        val config = configFrom(options, stored = false)
        HubHost(config).use { host ->
            host.start()
            out.println("MusicApp relay \"${config.name}\" $version")
            out.println("  data:       ${config.dataDir.absolutePath}")
            out.println("  listening:  ${config.bindHost}:${host.port} (TLS only)")
            out.println("  identity:   ${host.fingerprint}")
            out.println("  paired:     ${host.devices().count { !it.isRevoked }} device(s)")
            out.println()
            out.println("Pair a device with:  musicapp-relay pair --data-dir ${config.dataDir.path}")
            out.flush()
            awaitShutdown(host)
        }
        return EXIT_OK
    }

    private fun pair(options: Options): Int {
        val config = configFrom(options, stored = true)
        HubHost(config).use { host ->
            val ttlMinutes = options.ttlMinutes ?: (Protocol.PAIRING_TOKEN_TTL_MS / 60_000)
            if (ttlMinutes !in 1..60) throw UsageException("--ttl-minutes must be between 1 and 60")
            val link = host.createPairingLink(ttlMinutes * 60_000)
            out.println("Pairing code for \"${link.name}\" (valid for $ttlMinutes minutes, works once):")
            out.println()
            out.println(QrCode.encode(link.encode()).toTerminalString())
            out.println()
            out.println(link.encode())
            out.println()
            out.println("Scan the QR code with MusicApp on your phone (Settings > Sync), or paste the link on a computer.")
            out.println("Addresses in the code: ${link.addresses.joinToString(", ")}")
            if (config.publicAddresses.isEmpty() && link.addresses.all { it.host == "127.0.0.1" }) {
                err.println("Warning: no network address could be detected. Pass --public-address <host:port> so other devices can reach this relay.")
            }
            out.println("Anyone who gets this code before it is used or expires can join your library; do not share it.")
        }
        return EXIT_OK
    }

    private fun devices(options: Options): Int {
        HubHost(configFrom(options, stored = true)).use { host ->
            val devices = host.devices()
            if (devices.isEmpty()) {
                out.println("No devices are paired yet. Run 'musicapp-relay pair' to add one.")
                return EXIT_OK
            }
            val format = SimpleDateFormat("yyyy-MM-dd HH:mm")
            out.println("%-14s %-24s %-10s %-17s %s".format("ID", "NAME", "PLATFORM", "LAST SEEN", "STATUS"))
            devices.forEach {
                out.println(
                    "%-14s %-24s %-10s %-17s %s".format(
                        it.id.take(ID_COLUMN), it.name.take(24), it.platform.take(10), format.format(Date(it.lastSeenAt)),
                        if (it.isRevoked) "revoked" else "active",
                    ),
                )
            }
        }
        return EXIT_OK
    }

    private fun revoke(options: Options): Int {
        val id = options.positional.singleOrNull() ?: throw UsageException("revoke needs a device id (see 'musicapp-relay devices')")
        HubHost(configFrom(options, stored = true)).use { host ->
            return if (host.revoke(id)) {
                out.println("Revoked. That device can no longer sync.")
                EXIT_OK
            } else {
                err.println("No single active device matches '$id'. Use at least ${HubStore.MIN_ID_PREFIX} characters of the id from 'musicapp-relay devices'.")
                EXIT_FAILURE
            }
        }
    }

    /** Flags beat environment variables, which beat what a running `serve` stored, which beat defaults. */
    private fun configFrom(options: Options, stored: Boolean): HubConfig {
        val dataDir = File(options.dataDir ?: env("MUSICAPP_RELAY_DATA") ?: "relay-data")
        val defaults = HubConfig(
            dataDir = dataDir,
            name = options.name ?: env("MUSICAPP_RELAY_NAME") ?: defaultName(),
            kind = HubKind.RELAY,
            port = options.port ?: env("MUSICAPP_RELAY_PORT")?.toIntOrNull() ?: HubConfig.DEFAULT_PORT,
            bindHost = options.bind ?: env("MUSICAPP_RELAY_BIND") ?: "0.0.0.0",
            publicAddresses = parseAddresses(options.publicAddresses.ifEmpty { env("MUSICAPP_RELAY_ADDRESSES")?.split(',').orEmpty() }),
        )
        if (!stored) return defaults
        return HubHost.storedConfig(dataDir, defaults) { fromStore ->
            fromStore.copy(
                name = options.name ?: env("MUSICAPP_RELAY_NAME") ?: fromStore.name,
                port = options.port ?: env("MUSICAPP_RELAY_PORT")?.toIntOrNull() ?: fromStore.port,
                publicAddresses = defaults.publicAddresses.ifEmpty { fromStore.publicAddresses },
            )
        }
    }

    private fun parseAddresses(values: List<String>): List<HubAddress> = values.filter { it.isNotBlank() }.map {
        HubAddress.parseOrNull(it) ?: throw UsageException("'$it' is not a valid address; use host:port, for example relay.example.net:8443")
    }

    private fun defaultName(): String = runCatching { InetAddress.getLocalHost().hostName }.getOrNull()?.takeIf { it.isNotBlank() } ?: "MusicApp relay"

    private class UsageException(message: String) : RuntimeException(message)

    private class Options(
        val dataDir: String?,
        val port: Int?,
        val name: String?,
        val bind: String?,
        val ttlMinutes: Long?,
        val publicAddresses: List<String>,
        val positional: List<String>,
    ) {
        companion object {
            fun parse(args: List<String>): Options {
                var dataDir: String? = null
                var port: Int? = null
                var name: String? = null
                var bind: String? = null
                var ttl: Long? = null
                val addresses = mutableListOf<String>()
                val positional = mutableListOf<String>()
                var i = 0
                fun value(flag: String): String = args.getOrNull(++i) ?: throw UsageException("$flag needs a value")
                while (i < args.size) {
                    when (val arg = args[i]) {
                        "--data-dir" -> dataDir = value(arg)
                        "--port" -> port = value(arg).toIntOrNull()?.takeIf { it in 0..65535 } ?: throw UsageException("--port must be a number from 0 to 65535")
                        "--name" -> name = value(arg)
                        "--bind" -> bind = value(arg)
                        "--public-address" -> addresses.add(value(arg))
                        "--ttl-minutes" -> ttl = value(arg).toLongOrNull() ?: throw UsageException("--ttl-minutes must be a number")
                        else -> if (arg.startsWith("--")) throw UsageException("unknown option '$arg'") else positional.add(arg)
                    }
                    i++
                }
                return Options(dataDir, port, name, bind, ttl, addresses, positional)
            }
        }
    }

    companion object {
        const val EXIT_OK = 0
        const val EXIT_FAILURE = 1
        const val EXIT_USAGE = 2
        private const val ID_COLUMN = 12

        val USAGE = """
            musicapp-relay - the MusicApp sync relay

            Usage: musicapp-relay <command> [options]

            Commands:
              serve              Run the relay (TLS only) until stopped.
              pair               Print a one-time QR code and link that pairs a device.
              devices            List paired devices.
              revoke <id>        Remove a device so it can no longer sync.
              version            Print the version.

            Options (each also has an environment variable):
              --data-dir DIR           Where the relay keeps its data         [MUSICAPP_RELAY_DATA, default ./relay-data]
              --port N                 Port to listen on                      [MUSICAPP_RELAY_PORT, default 8443]
              --name NAME              Name shown in the app                  [MUSICAPP_RELAY_NAME, default the host name]
              --bind HOST              Address to listen on                   [MUSICAPP_RELAY_BIND, default 0.0.0.0]
              --public-address H:P     Address devices should use; repeatable [MUSICAPP_RELAY_ADDRESSES, comma separated]
              --ttl-minutes N          How long a pairing code lasts (pair)   [default 10]

            The relay and the pair command share the data directory, so 'pair' works while 'serve' is running.
            In a container, or behind a router or tunnel, give --public-address: the relay cannot know the
            address other devices reach it on.
        """.trimIndent()

        /**
         * Waits until the process is told to stop. A SIGTERM (systemctl stop, docker stop) ends the JVM without
         * unwinding this thread, so the hub is closed from a shutdown hook: in-flight requests finish, and the
         * database is closed cleanly instead of being left for SQLite to recover.
         */
        private fun blockUntilKilled(host: HubHost) {
            Runtime.getRuntime().addShutdownHook(Thread({ runCatching { host.close() } }, "relay-shutdown"))
            Thread.currentThread().join()
        }
    }
}
