package com.crazyman28.musicapp.desktop.media.windows

import com.sun.jna.Memory
import com.sun.jna.Pointer
import com.sun.jna.ptr.IntByReference
import com.sun.jna.ptr.PointerByReference
import java.util.concurrent.Executors
import java.util.concurrent.TimeUnit

/**
 * Which other processes are playing sound right now, read from the default output device's audio
 * sessions (WASAPI: IMMDeviceEnumerator -> IAudioSessionManager2 -> IAudioSessionEnumerator, with
 * each session's IAudioMeterInformation peak). Feeds
 * [com.crazyman28.musicapp.desktop.media.OtherAudioPauseDecider] with "pid:N" sources.
 *
 * All COM calls run on one MTA thread owned by this class.
 */
class WindowsAudioSessions : AutoCloseable {
    private val thread = Executors.newSingleThreadExecutor { r -> Thread(r, "MusicApp-AudioSessions").apply { isDaemon = true } }
    private var enumerator: ComPtr? = null
    private var manager: ComPtr? = null
    private var managerAcquiredAt = 0L

    /** Source id to "audible"; empty when the audio stack is unavailable. Blocks for at most a second. */
    fun sample(): Map<String, Boolean> =
        runCatching { thread.submit<Map<String, Boolean>> { sampleOnThread() }.get(1, TimeUnit.SECONDS) }.getOrDefault(emptyMap())

    private fun sampleOnThread(): Map<String, Boolean> {
        val sessionManager = sessionManager()
        val sessions = sessionManager.callForPtr(5) // IAudioSessionManager2::GetSessionEnumerator
        try {
            val count = IntByReference()
            check(sessions.call(3, count), "GetCount")
            val result = HashMap<String, Boolean>()
            for (i in 0 until count.value) {
                val control = runCatching { sessions.callForPtr(4, i) }.getOrNull() ?: continue // GetSession
                try {
                    readSession(control)?.let { (pid, audible) -> result["pid:$pid"] = (result["pid:$pid"] ?: false) || audible }
                } finally {
                    control.release()
                }
            }
            return result
        } catch (t: Throwable) {
            // The device may have changed (headphones plugged in): start over next time.
            dropManager()
            throw t
        } finally {
            sessions.release()
        }
    }

    private fun readSession(control: ComPtr): Pair<Int, Boolean>? {
        val control2 = control.queryInterface(IID_AUDIO_SESSION_CONTROL2) ?: return null
        val meter = control.queryInterface(IID_AUDIO_METER_INFORMATION)
        try {
            val state = IntByReference()
            control2.call(3, state) // IAudioSessionControl::GetState
            val pid = IntByReference()
            control2.call(14, pid) // IAudioSessionControl2::GetProcessId
            // IsSystemSoundsSession returns S_OK for the Windows sounds session, S_FALSE otherwise.
            val isSystem = control2.call(15) == S_OK
            val peak = Memory(4).apply { setFloat(0, 0f) }
            meter?.call(3, peak) // IAudioMeterInformation::GetPeakValue
            return pid.value to WindowsMediaMapping.isAudible(state.value, peak.getFloat(0), isSystem)
        } finally {
            meter?.release()
            control2.release()
        }
    }

    private fun sessionManager(): ComPtr {
        val now = System.currentTimeMillis()
        // Re-resolve the default device now and then so output switches are followed.
        if (manager != null && now - managerAcquiredAt > REFRESH_MS) dropManager()
        manager?.let { return it }
        if (enumerator == null) {
            Ole.initializeMultithreaded()
            enumerator = Ole.createInstance(CLSID_MM_DEVICE_ENUMERATOR, IID_MM_DEVICE_ENUMERATOR)
        }
        val device = enumerator!!.callForPtr(4, 0 /* eRender */, 1 /* eMultimedia */) // GetDefaultAudioEndpoint
        try {
            val out = PointerByReference()
            // IMMDevice::Activate(IID_IAudioSessionManager2, CLSCTX_ALL, NULL, &out)
            check(device.call(3, com.sun.jna.platform.win32.Guid.GUID.ByReference(IID_AUDIO_SESSION_MANAGER2), 0x17, Pointer.NULL, out), "Activate")
            managerAcquiredAt = now
            return ComPtr(out.value).also { manager = it }
        } finally {
            device.release()
        }
    }

    private fun dropManager() {
        manager?.release()
        manager = null
    }

    override fun close() {
        runCatching {
            thread.submit {
                dropManager()
                enumerator?.release()
                enumerator = null
            }.get(1, TimeUnit.SECONDS)
        }
        thread.shutdown()
    }

    private companion object {
        const val REFRESH_MS = 10_000L
        val CLSID_MM_DEVICE_ENUMERATOR = guid("bcde0395-e52f-467c-8e3d-c4579291692e")
        val IID_MM_DEVICE_ENUMERATOR = guid("a95664d2-9614-4f35-a746-de8db63617e6")
        val IID_AUDIO_SESSION_MANAGER2 = guid("77aa99a0-1bd6-484f-8bc7-2c654c9a9b6f")
        val IID_AUDIO_SESSION_CONTROL2 = guid("bfb7ff88-7239-4fc9-8fa2-07c950be9c6d")
        val IID_AUDIO_METER_INFORMATION = guid("c02216f6-8c67-4b5b-9d00-d008e73e0064")
    }
}
