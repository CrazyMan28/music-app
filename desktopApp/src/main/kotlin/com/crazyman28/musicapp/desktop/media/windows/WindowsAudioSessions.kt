package com.crazyman28.musicapp.desktop.media.windows

import com.crazyman28.musicapp.desktop.media.AudioSourceSample
import com.sun.jna.Memory
import com.sun.jna.Pointer
import com.sun.jna.ptr.IntByReference
import com.sun.jna.ptr.PointerByReference
import java.util.concurrent.TimeUnit

/**
 * Which other processes are playing sound right now, read from the default output device's audio
 * sessions (WASAPI: IMMDeviceEnumerator -> IAudioSessionManager2 -> IAudioSessionEnumerator, with
 * each session's IAudioMeterInformation peak). Feeds
 * [com.crazyman28.musicapp.desktop.media.OtherAudioPauseDecider] with "pid:N" sources.
 *
 * The default device's id is checked on every sample, so a switch (headphones plugged in, a
 * Bluetooth headset connecting) is followed at once rather than after a refresh timer - during which
 * every stream would look silent on the old device and then reappear as "new" on the new one. The
 * samples right after a switch are marked [AudioSourceSample.alreadyPresent] for the same reason.
 *
 * All COM calls run on one MTA thread owned by this class.
 */
class WindowsAudioSessions : AutoCloseable {
    private val thread = ComThread("MusicApp-AudioSessions")
    private val device = DefaultDeviceTracker()
    private var enumerator: ComPtr? = null
    private var manager: ComPtr? = null

    /**
     * Source id to "audible"; empty when the audio stack is unavailable. Blocks for at most a second,
     * and returns empty at once while an earlier sample is still stuck in a COM call.
     */
    fun sample(): AudioSourceSample =
        runCatching { thread.trySubmit { sampleOnThread() }?.get(1, TimeUnit.SECONDS) }.getOrNull() ?: AudioSourceSample(emptyMap())

    private fun sampleOnThread(): AudioSourceSample {
        val sessionManager = sessionManager()
        val alreadyPresent = device.isSettling(System.currentTimeMillis())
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
            return AudioSourceSample(result, alreadyPresent)
        } catch (t: Throwable) {
            // Something went wrong with the device: start over next time.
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

    /** The session manager of the current default output device, re-activated when that device changed. */
    private fun sessionManager(): ComPtr {
        if (enumerator == null) {
            Ole.initializeMultithreaded()
            enumerator = Ole.createInstance(CLSID_MM_DEVICE_ENUMERATOR, IID_MM_DEVICE_ENUMERATOR)
        }
        val endpoint = enumerator!!.callForPtr(4, 0 /* eRender */, 1 /* eMultimedia */) // GetDefaultAudioEndpoint
        try {
            if (device.changed(deviceId(endpoint), System.currentTimeMillis())) dropManager()
            manager?.let { return it }
            val out = PointerByReference()
            // IMMDevice::Activate(IID_IAudioSessionManager2, CLSCTX_ALL, NULL, &out)
            check(endpoint.call(3, com.sun.jna.platform.win32.Guid.GUID.ByReference(IID_AUDIO_SESSION_MANAGER2), 0x17, Pointer.NULL, out), "Activate")
            return ComPtr(out.value).also { manager = it }
        } finally {
            endpoint.release()
        }
    }

    /** IMMDevice::GetId (slot 5): a CoTaskMemAlloc'd string that identifies the endpoint. */
    private fun deviceId(endpoint: ComPtr): String? {
        val out = PointerByReference()
        if (endpoint.call(5, out) != S_OK || out.value == null) return null
        return try {
            out.value.getWideString(0)
        } finally {
            Ole.taskMemFree(out.value)
        }
    }

    private fun dropManager() {
        manager?.release()
        manager = null
    }

    override fun close() {
        runCatching {
            thread.trySubmit {
                dropManager()
                device.forget()
                enumerator?.release()
                enumerator = null
            }?.get(1, TimeUnit.SECONDS)
        }
        thread.shutdown()
    }

    private companion object {
        val CLSID_MM_DEVICE_ENUMERATOR = guid("bcde0395-e52f-467c-8e3d-c4579291692e")
        val IID_MM_DEVICE_ENUMERATOR = guid("a95664d2-9614-4f35-a746-de8db63617e6")
        val IID_AUDIO_SESSION_MANAGER2 = guid("77aa99a0-1bd6-484f-8bc7-2c654c9a9b6f")
        val IID_AUDIO_SESSION_CONTROL2 = guid("bfb7ff88-7239-4fc9-8fa2-07c950be9c6d")
        val IID_AUDIO_METER_INFORMATION = guid("c02216f6-8c67-4b5b-9d00-d008e73e0064")
    }
}

/**
 * Follows the default output device by its endpoint id, for [WindowsAudioSessions]: [changed] says
 * when the session manager must be re-activated (first sample, a switch, or after [forget]), and
 * [isSettling] covers the [SETTLE_MS] after a switch, while apps reopen their streams on the new
 * device one by one - sessions found then were playing before and are not newcomers.
 */
internal class DefaultDeviceTracker {
    private var known = false
    private var last: String? = null
    private var changedAtMs = Long.MIN_VALUE

    fun changed(deviceId: String?, nowMs: Long = 0L): Boolean {
        val changed = !known || deviceId != last
        known = true
        last = deviceId
        if (changed) changedAtMs = nowMs
        return changed
    }

    fun isSettling(nowMs: Long): Boolean = changedAtMs != Long.MIN_VALUE && nowMs - changedAtMs < SETTLE_MS

    /** Forget the device, e.g. after a COM error, so the next sample re-resolves it. */
    fun forget() {
        known = false
    }

    companion object {
        const val SETTLE_MS = 2_000L
    }
}
