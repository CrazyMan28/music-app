package com.crazyman28.musicapp.desktop.media.windows

import com.sun.jna.Function
import com.sun.jna.Memory
import com.sun.jna.NativeLibrary
import com.sun.jna.Pointer
import com.sun.jna.WString
import com.sun.jna.platform.win32.Guid
import com.sun.jna.ptr.PointerByReference

/*
 * Just enough COM / WinRT over JNA for the media overlay and the audio-session watcher. Calls go
 * straight through vtables by slot number (the slot of each method is noted where it is used),
 * which avoids a code generator or a native helper DLL. x64 Windows has one calling convention, so
 * every call uses Function.ALT_CONVENTION (stdcall) for clarity on 32-bit builds too.
 *
 * Only ever loaded on Windows: callers check the OS before touching anything here.
 */

internal const val S_OK = 0

/** A raw COM interface pointer. */
@JvmInline
internal value class ComPtr(val pointer: Pointer) {
    /** Calls vtable slot [slot] with `this` first, returning the HRESULT. */
    fun call(slot: Int, vararg args: Any?): Int {
        val vtable = pointer.getPointer(0)
        val fn = Function.getFunction(vtable.getPointer(slot.toLong() * com.sun.jna.Native.POINTER_SIZE), Function.ALT_CONVENTION)
        return fn.invokeInt(arrayOf(pointer, *args))
    }

    /** Calls a method whose last parameter is an out interface pointer. */
    fun callForPtr(slot: Int, vararg args: Any?): ComPtr {
        val out = PointerByReference()
        check(call(slot, *args, out), "slot $slot")
        return ComPtr(out.value ?: error("slot $slot returned null"))
    }

    fun queryInterface(iid: Guid.GUID): ComPtr? {
        val out = PointerByReference()
        return if (call(0, iid.toByValue(), out) == S_OK && out.value != null) ComPtr(out.value) else null
    }

    fun release() {
        runCatching { call(2) }
    }

    private fun Guid.GUID.toByValue(): Guid.GUID.ByReference = Guid.GUID.ByReference(this)
}

internal fun check(hr: Int, what: String) {
    if (hr < 0) throw IllegalStateException("$what failed: HRESULT 0x%08x".format(hr))
}

internal fun guid(text: String): Guid.GUID = Guid.GUID.fromString("{$text}")

/** WinRT runtime entry points from combase.dll. */
internal object WinRt {
    private val combase by lazy { NativeLibrary.getInstance("combase") }

    private fun fn(name: String) = combase.getFunction(name, Function.ALT_CONVENTION)

    /** RO_INIT_MULTITHREADED: the media overlay and audio objects are agile, so no UI thread is needed. */
    fun initializeMultithreaded() {
        val hr = fn("RoInitialize").invokeInt(arrayOf(1))
        // S_FALSE (already initialised) and RPC_E_CHANGED_MODE (someone chose STA) are both usable.
        if (hr < 0 && hr != RPC_E_CHANGED_MODE) check(hr, "RoInitialize")
    }

    fun createHString(text: String): Pointer {
        val out = PointerByReference()
        check(fn("WindowsCreateString").invokeInt(arrayOf(WString(text), text.length, out)), "WindowsCreateString")
        return out.value ?: Pointer.NULL
    }

    fun deleteHString(hstring: Pointer?) {
        if (hstring != null && hstring != Pointer.NULL) runCatching { fn("WindowsDeleteString").invokeInt(arrayOf(hstring)) }
    }

    fun activationFactory(className: String, iid: Guid.GUID): ComPtr {
        val name = createHString(className)
        try {
            val out = PointerByReference()
            check(fn("RoGetActivationFactory").invokeInt(arrayOf(name, Guid.GUID.ByReference(iid), out)), "RoGetActivationFactory($className)")
            return ComPtr(out.value)
        } finally {
            deleteHString(name)
        }
    }

    /** Runs [block] with a temporary HSTRING for [text]. */
    inline fun <T> withHString(text: String, block: (Pointer) -> T): T {
        val h = createHString(text)
        try {
            return block(h)
        } finally {
            deleteHString(h)
        }
    }

    private const val RPC_E_CHANGED_MODE = 0x80010106.toInt()
}

/** Plain COM entry points from ole32.dll. */
internal object Ole {
    private val ole32 by lazy { NativeLibrary.getInstance("ole32") }

    fun initializeMultithreaded() {
        val hr = ole32.getFunction("CoInitializeEx", Function.ALT_CONVENTION).invokeInt(arrayOf(Pointer.NULL, 0 /* COINIT_MULTITHREADED */))
        if (hr < 0 && hr != 0x80010106.toInt()) check(hr, "CoInitializeEx")
    }

    fun createInstance(clsid: Guid.GUID, iid: Guid.GUID): ComPtr {
        val out = PointerByReference()
        val hr = ole32.getFunction("CoCreateInstance", Function.ALT_CONVENTION)
            .invokeInt(arrayOf(Guid.GUID.ByReference(clsid), Pointer.NULL, CLSCTX_ALL, Guid.GUID.ByReference(iid), out))
        check(hr, "CoCreateInstance")
        return ComPtr(out.value)
    }

    /** Frees memory COM handed us (e.g. the string from IMMDevice::GetId). */
    fun taskMemFree(pointer: Pointer?) {
        if (pointer != null) runCatching { ole32.getFunction("CoTaskMemFree", Function.ALT_CONVENTION).invokeVoid(arrayOf(pointer)) }
    }

    private const val CLSCTX_ALL = 0x17
}

/** Scratch memory for one out-parameter of [size] bytes. */
internal fun outParam(size: Int): Memory = Memory(size.toLong()).apply { clear() }
