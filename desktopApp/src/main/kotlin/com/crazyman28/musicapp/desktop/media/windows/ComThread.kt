package com.crazyman28.musicapp.desktop.media.windows

import java.util.concurrent.Executors
import java.util.concurrent.Future
import java.util.concurrent.RejectedExecutionException

/**
 * The one thread a COM/WinRT helper makes all its calls on, with the two guards the media code needs:
 *
 * - [trySubmit] refuses new work while the previous [trySubmit] task is still running. The audio
 *   session sampler is polled every 250 ms and waits at most a second; if a COM call stalls (a
 *   driver hang, a device being torn down) a plain executor would queue a new sample every poll and
 *   grow without bound, then replay them all at once.
 * - Work handed over after [shutdown] is dropped instead of throwing RejectedExecutionException, so
 *   a playback-state update that races the app's quit is harmless.
 *
 * Plain Java: no COM is touched here, so it is tested on any OS.
 */
internal class ComThread(name: String) {
    private val executor = Executors.newSingleThreadExecutor { r -> Thread(r, name).apply { isDaemon = true } }

    @Volatile private var pending: Future<*>? = null

    /** Runs [task] later on the thread; a no-op once shut down. */
    fun execute(task: () -> Unit) {
        if (executor.isShutdown) return
        try {
            executor.execute(task)
        } catch (_: RejectedExecutionException) {
            // Shut down between the check and the call.
        }
    }

    /** Runs [task] on the thread unless the previous one is still running; null when refused or shut down. */
    @Synchronized
    fun <T> trySubmit(task: () -> T): Future<T>? {
        if (executor.isShutdown || pending?.isDone == false) return null
        return try {
            executor.submit<T>(task).also { pending = it }
        } catch (_: RejectedExecutionException) {
            null
        }
    }

    fun shutdown() = executor.shutdown()
}
