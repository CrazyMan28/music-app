package com.crazyman28.musicapp.desktop.media.windows

import com.crazyman28.musicapp.desktop.media.MediaCommand
import com.sun.jna.platform.win32.Kernel32
import com.sun.jna.platform.win32.User32
import com.sun.jna.platform.win32.WinDef
import com.sun.jna.platform.win32.WinUser
import java.util.concurrent.CountDownLatch
import java.util.concurrent.Executors
import java.util.concurrent.LinkedBlockingQueue
import java.util.concurrent.TimeUnit

/**
 * Fallback for when the media overlay (SMTC) cannot be set up: a low-level keyboard hook that sees
 * the keyboard's media keys even while MusicApp is in the background. It only observes (every key
 * is passed on), so other players and Windows' own volume keys keep working. Headset buttons do
 * not come through here - that needs [WindowsSmtc].
 *
 * Windows silently removes a low-level hook whose callback is slow (LowLevelHooksTimeout, ~1 s at
 * most, less on some systems) - and a GC pause or a busy UI thread can be that slow. So the callback
 * only hands the key to a [MediaKeyDispatcher] and returns, and the hook is re-installed every
 * [REINSTALL_MS] in case Windows dropped it anyway (it says nothing when it does). This class is
 * only used when SMTC is not, so the re-install never fights SMTC for the keys.
 */
class WindowsMediaKeyHook(onCommand: (MediaCommand) -> Unit) : AutoCloseable {
    private val dispatcher = MediaKeyDispatcher(onCommand)
    private var thread: Thread? = null
    @Volatile private var threadId: Int = 0
    @Volatile private var hook: WinUser.HHOOK? = null
    private val reinstaller = Executors.newSingleThreadScheduledExecutor { r -> Thread(r, "MusicApp-MediaKeysWatchdog").apply { isDaemon = true } }

    // Hard reference: Windows calls this for every key press while the hook is installed.
    private val proc = WinUser.LowLevelKeyboardProc { nCode, wParam, info ->
        if (nCode >= 0 && wParam.toInt() == WinUser.WM_KEYDOWN) dispatcher.offer(info.vkCode)
        User32.INSTANCE.CallNextHookEx(hook, nCode, wParam, WinDef.LPARAM(com.sun.jna.Pointer.nativeValue(info.pointer)))
    }

    private fun install(): WinUser.HHOOK =
        User32.INSTANCE.SetWindowsHookEx(WinUser.WH_KEYBOARD_LL, proc, Kernel32.INSTANCE.GetModuleHandle(null), 0)
            ?: error("SetWindowsHookEx failed: ${Kernel32.INSTANCE.GetLastError()}")

    fun start() {
        val started = CountDownLatch(1)
        var failure: Throwable? = null
        thread = Thread({
            try {
                threadId = Kernel32.INSTANCE.GetCurrentThreadId()
                hook = install()
            } catch (t: Throwable) {
                failure = t
            } finally {
                started.countDown()
            }
            if (failure != null) return@Thread
            // Low-level hooks are called on the installing thread, which must pump messages.
            val msg = WinUser.MSG()
            while (User32.INSTANCE.GetMessage(msg, null, 0, 0) > 0) {
                if (msg.message == WM_REINSTALL_HOOK) {
                    // Install the new hook before removing the old one, so no key is missed.
                    runCatching { install() }.onSuccess { fresh ->
                        hook?.let { User32.INSTANCE.UnhookWindowsHookEx(it) }
                        hook = fresh
                    }
                    continue
                }
                User32.INSTANCE.TranslateMessage(msg)
                User32.INSTANCE.DispatchMessage(msg)
            }
            hook?.let { User32.INSTANCE.UnhookWindowsHookEx(it) }
        }, "MusicApp-MediaKeys").apply { isDaemon = true; start() }
        started.await(5, TimeUnit.SECONDS)
        failure?.let { dispatcher.close(); reinstaller.shutdown(); throw it }
        // The hook can only be (re)installed on its own thread, so ask that thread to do it.
        reinstaller.scheduleWithFixedDelay({
            if (threadId != 0) User32.INSTANCE.PostThreadMessage(threadId, WM_REINSTALL_HOOK, WinDef.WPARAM(0), WinDef.LPARAM(0))
        }, REINSTALL_MS, REINSTALL_MS, TimeUnit.MILLISECONDS)
    }

    override fun close() {
        reinstaller.shutdownNow()
        if (threadId != 0) User32.INSTANCE.PostThreadMessage(threadId, WinUser.WM_QUIT, WinDef.WPARAM(0), WinDef.LPARAM(0))
        dispatcher.close()
    }

    private companion object {
        const val REINSTALL_MS = 60_000L
        /** WM_APP + 1: our own thread message. */
        const val WM_REINSTALL_HOOK = 0x8001
    }
}

/**
 * The keyboard hook's hand-off: [offer] is what the hook callback calls - it maps the virtual key,
 * queues media keys and returns at once - and one daemon thread runs [onCommand] for them in order.
 * Plain Java, so it is tested on any OS.
 */
internal class MediaKeyDispatcher(private val onCommand: (MediaCommand) -> Unit) : AutoCloseable {
    private val queue = LinkedBlockingQueue<MediaCommand>(QUEUE_CAPACITY)

    @Volatile private var closed = false

    private val worker = Thread({
        while (!closed) {
            val command = try {
                queue.take()
            } catch (_: InterruptedException) {
                break
            }
            runCatching { onCommand(command) }
        }
    }, "MusicApp-MediaKeyDispatch").apply { isDaemon = true; start() }

    /** True when [vkCode] is a media key and was queued; never blocks (a full queue drops the key). */
    fun offer(vkCode: Int): Boolean {
        if (closed) return false
        val command = MediaCommand.fromWindowsVirtualKey(vkCode) ?: return false
        return queue.offer(command)
    }

    override fun close() {
        closed = true
        worker.interrupt()
    }

    private companion object {
        const val QUEUE_CAPACITY = 64
    }
}
