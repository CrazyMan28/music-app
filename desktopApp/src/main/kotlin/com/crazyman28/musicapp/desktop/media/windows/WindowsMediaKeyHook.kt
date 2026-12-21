package com.crazyman28.musicapp.desktop.media.windows

import com.crazyman28.musicapp.desktop.media.MediaCommand
import com.sun.jna.platform.win32.Kernel32
import com.sun.jna.platform.win32.User32
import com.sun.jna.platform.win32.WinDef
import com.sun.jna.platform.win32.WinUser
import java.util.concurrent.CountDownLatch
import java.util.concurrent.TimeUnit

/**
 * Fallback for when the media overlay (SMTC) cannot be set up: a low-level keyboard hook that sees
 * the keyboard's media keys even while MusicApp is in the background. It only observes (every key
 * is passed on), so other players and Windows' own volume keys keep working. Headset buttons do
 * not come through here - that needs [WindowsSmtc].
 */
class WindowsMediaKeyHook(private val onCommand: (MediaCommand) -> Unit) : AutoCloseable {
    private var thread: Thread? = null
    @Volatile private var threadId: Int = 0
    private var hook: WinUser.HHOOK? = null

    // Hard reference: Windows calls this for every key press while the hook is installed.
    private val proc = WinUser.LowLevelKeyboardProc { nCode, wParam, info ->
        if (nCode >= 0 && wParam.toInt() == WinUser.WM_KEYDOWN) {
            MediaCommand.fromWindowsVirtualKey(info.vkCode)?.let { runCatching { onCommand(it) } }
        }
        User32.INSTANCE.CallNextHookEx(hook, nCode, wParam, WinDef.LPARAM(com.sun.jna.Pointer.nativeValue(info.pointer)))
    }

    fun start() {
        val started = CountDownLatch(1)
        var failure: Throwable? = null
        thread = Thread({
            try {
                threadId = Kernel32.INSTANCE.GetCurrentThreadId()
                val module = Kernel32.INSTANCE.GetModuleHandle(null)
                hook = User32.INSTANCE.SetWindowsHookEx(WinUser.WH_KEYBOARD_LL, proc, module, 0)
                    ?: error("SetWindowsHookEx failed: ${Kernel32.INSTANCE.GetLastError()}")
            } catch (t: Throwable) {
                failure = t
            } finally {
                started.countDown()
            }
            if (failure != null) return@Thread
            // Low-level hooks are called on the installing thread, which must pump messages.
            val msg = WinUser.MSG()
            while (User32.INSTANCE.GetMessage(msg, null, 0, 0) > 0) {
                User32.INSTANCE.TranslateMessage(msg)
                User32.INSTANCE.DispatchMessage(msg)
            }
            hook?.let { User32.INSTANCE.UnhookWindowsHookEx(it) }
        }, "MusicApp-MediaKeys").apply { isDaemon = true; start() }
        started.await(5, TimeUnit.SECONDS)
        failure?.let { throw it }
    }

    override fun close() {
        if (threadId != 0) User32.INSTANCE.PostThreadMessage(threadId, WinUser.WM_QUIT, WinDef.WPARAM(0), WinDef.LPARAM(0))
    }
}
