package com.crazyman28.musicapp.desktop.media.linux

import java.io.File
import java.util.concurrent.TimeUnit
import org.junit.Assume.assumeTrue

/**
 * A throwaway D-Bus session bus for one test, so MPRIS tests never touch the developer's desktop.
 * Tests are skipped (not failed) on machines without dbus-daemon, e.g. Windows CI.
 */
internal class PrivateSessionBus : AutoCloseable {
    private val process: Process
    val address: String

    init {
        val daemon = listOf("/usr/bin/dbus-daemon", "/bin/dbus-daemon").firstOrNull { File(it).canExecute() }
        assumeTrue("dbus-daemon is not installed", daemon != null)
        process = ProcessBuilder(daemon!!, "--session", "--nofork", "--nopidfile", "--print-address=1")
            .redirectErrorStream(false)
            .start()
        address = process.inputStream.bufferedReader().readLine()?.trim().orEmpty()
        assumeTrue("dbus-daemon did not start", address.isNotEmpty())
    }

    override fun close() {
        process.destroy()
        process.waitFor(5, TimeUnit.SECONDS)
    }
}
