package com.crazyman28.musicapp.desktop.media.windows

import com.crazyman28.musicapp.desktop.media.MediaCommand
import com.crazyman28.musicapp.playback.PlaybackUiState
import com.sun.jna.Callback
import com.sun.jna.Memory
import com.sun.jna.Pointer
import com.sun.jna.platform.win32.Guid
import com.sun.jna.ptr.IntByReference
import java.util.concurrent.TimeUnit

/**
 * Windows' System Media Transport Controls for the main window: what makes MusicApp show up in the
 * Windows media overlay (volume flyout / quick settings) like Spotify, and - the important part -
 * how Windows routes the keyboard's Play/Pause, Next and Previous keys and Bluetooth or wired
 * headset buttons (AVRCP) to the app. A keyboard hook alone never sees headset buttons.
 *
 * WinRT is reached over JNA by vtable slot (see Com.kt). All calls run on one MTA thread owned by
 * this class; ButtonPressed arrives on a WinRT thread-pool thread and is handed to [onCommand]
 * which the app marshals to the UI thread.
 */
class WindowsSmtc(
    private val hwnd: Pointer,
    private val onCommand: (MediaCommand) -> Unit,
) : AutoCloseable {
    private val thread = ComThread("MusicApp-SMTC")
    private var smtc: ComPtr? = null
    private var displayUpdater: ComPtr? = null
    private var music: ComPtr? = null
    private var buttonToken: Memory? = null
    private var lastShown: Shown? = null

    // Hard references: the native side keeps calling into these for as long as we are registered.
    private val handler = ButtonPressedHandler()

    /** Throws when SMTC is unavailable (very old Windows, or an API mismatch); the caller falls back to a key hook. */
    fun start() {
        val started = thread.trySubmit {
            WinRt.initializeMultithreaded()
            val interop = WinRt.activationFactory(SMTC_CLASS, IID_SMTC_INTEROP)
            try {
                // ISystemMediaTransportControlsInterop::GetForWindow (slot 6, after IInspectable).
                val out = com.sun.jna.ptr.PointerByReference()
                check(interop.call(6, hwnd, Guid.GUID.ByReference(IID_SMTC), out), "GetForWindow")
                smtc = ComPtr(out.value)
            } finally {
                interop.release()
            }
            val controls = smtc!!
            check(controls.call(SLOT_PUT_IS_ENABLED, 1), "put_IsEnabled")
            check(controls.call(SLOT_PUT_IS_PLAY_ENABLED, 1), "put_IsPlayEnabled")
            check(controls.call(SLOT_PUT_IS_PAUSE_ENABLED, 1), "put_IsPauseEnabled")
            check(controls.call(SLOT_PUT_IS_STOP_ENABLED, 1), "put_IsStopEnabled")
            check(controls.call(SLOT_PUT_IS_NEXT_ENABLED, 1), "put_IsNextEnabled")
            check(controls.call(SLOT_PUT_IS_PREVIOUS_ENABLED, 1), "put_IsPreviousEnabled")
            val token = Memory(8).apply { clear() }
            check(controls.call(SLOT_ADD_BUTTON_PRESSED, handler.pointer, token), "add_ButtonPressed")
            buttonToken = token
            displayUpdater = controls.callForPtr(SLOT_GET_DISPLAY_UPDATER)
            // MediaPlaybackType.Music, then the music properties to fill in on every song change.
            check(displayUpdater!!.call(7, 1), "put_Type")
            music = displayUpdater!!.callForPtr(12)
        } ?: error("SMTC thread unavailable")
        started.get(10, TimeUnit.SECONDS)
    }

    /**
     * Mirrors [state] into the overlay: status always, title/artist/art when the song changes. A
     * no-op after [close] (the thread is gone), so a state change racing the quit is harmless.
     */
    fun update(state: PlaybackUiState) {
        if (smtc == null) return
        thread.execute {
            runCatching {
                smtc?.call(SLOT_PUT_PLAYBACK_STATUS, WindowsMediaMapping.smtcPlaybackStatus(state))
                val shown = Shown(state.songId, state.title, state.artist, state.artworkUrl)
                if (shown != lastShown) {
                    lastShown = shown
                    showSong(shown)
                }
            }
        }
    }

    private fun showSong(shown: Shown) {
        val updater = displayUpdater ?: return
        val props = music ?: return
        WinRt.withHString(shown.title) { props.call(7, it) } // put_Title
        WinRt.withHString(shown.artist) { props.call(11, it) } // put_Artist
        runCatching { putThumbnail(updater, shown.artworkUrl) }
        updater.call(17) // Update
    }

    /** Thumbnail = RandomAccessStreamReference.CreateFromUri(new Uri(url)); Windows downloads it itself. */
    private fun putThumbnail(updater: ComPtr, url: String?) {
        if (url == null || !(url.startsWith("https://") || url.startsWith("http://"))) {
            updater.call(11, Pointer.NULL) // put_Thumbnail(null)
            return
        }
        val uriFactory = WinRt.activationFactory("Windows.Foundation.Uri", IID_URI_FACTORY)
        val streamStatics = WinRt.activationFactory("Windows.Storage.Streams.RandomAccessStreamReference", IID_STREAM_REFERENCE_STATICS)
        try {
            val uri = WinRt.withHString(url) { uriFactory.callForPtr(6, it) } // CreateUri
            try {
                val reference = streamStatics.callForPtr(7, uri.pointer) // CreateFromUri
                try {
                    updater.call(11, reference.pointer) // put_Thumbnail
                } finally {
                    reference.release()
                }
            } finally {
                uri.release()
            }
        } finally {
            uriFactory.release()
            streamStatics.release()
        }
    }

    override fun close() {
        runCatching {
            thread.trySubmit {
                runCatching {
                    val token = buttonToken
                    if (token != null) smtc?.call(SLOT_REMOVE_BUTTON_PRESSED, token.getLong(0))
                    smtc?.call(SLOT_PUT_IS_ENABLED, 0)
                }
                music?.release()
                displayUpdater?.release()
                smtc?.release()
                smtc = null
            }?.get(2, TimeUnit.SECONDS)
        }
        thread.shutdown()
    }

    private data class Shown(val songId: Long?, val title: String, val artist: String, val artworkUrl: String?)

    /**
     * A hand-built COM object implementing TypedEventHandler<SystemMediaTransportControls,
     * SystemMediaTransportControlsButtonPressedEventArgs>: IUnknown (slots 0-2) plus Invoke (slot 3).
     */
    private inner class ButtonPressedHandler {
        private val queryInterface = ComQueryInterface { self, iid, out ->
            if (ButtonPressedDelegate.answersQueryInterface(Guid.GUID(iid))) {
                out.setPointer(0, self)
                S_OK
            } else {
                out.setPointer(0, Pointer.NULL)
                E_NOINTERFACE
            }
        }

        // The object lives as long as this class; reference counts only need to look plausible.
        private val addRef = ComAddRef { 1 }
        private val release = ComRelease { 1 }

        private val invoke = ComEventInvoke { _, _, args ->
            runCatching {
                if (args != null) {
                    // ISystemMediaTransportControlsButtonPressedEventArgs::get_Button (slot 6).
                    val button = IntByReference()
                    if (ComPtr(args).call(6, button) == S_OK) {
                        MediaCommand.fromSmtcButton(button.value)?.let(onCommand)
                    }
                }
            }
            S_OK
        }

        private val vtable = Memory(4L * com.sun.jna.Native.POINTER_SIZE).apply {
            listOf<Callback>(queryInterface, addRef, release, invoke).forEachIndexed { i, cb ->
                setPointer(i.toLong() * com.sun.jna.Native.POINTER_SIZE, com.sun.jna.CallbackReference.getFunctionPointer(cb))
            }
        }

        val pointer: Pointer = Memory(com.sun.jna.Native.POINTER_SIZE.toLong()).apply { setPointer(0, vtable) }
    }

    private companion object {
        const val SMTC_CLASS = "Windows.Media.SystemMediaTransportControls"
        val IID_SMTC_INTEROP = guid("ddb0472d-c911-4a1f-86d9-dc3d71a95f5a")
        val IID_SMTC = guid("99fa3ff4-1742-42a6-902e-087d41f965ec")
        val IID_URI_FACTORY = guid("44a9796f-723e-4fdf-a218-033e75b0c084")
        val IID_STREAM_REFERENCE_STATICS = guid("857309dc-3fbf-4e7d-986f-ef3b1a07a964")
        const val E_NOINTERFACE = 0x80004002.toInt()

        // ISystemMediaTransportControls vtable slots (IInspectable takes 0-5).
        const val SLOT_PUT_PLAYBACK_STATUS = 7
        const val SLOT_GET_DISPLAY_UPDATER = 8
        const val SLOT_PUT_IS_ENABLED = 11
        const val SLOT_PUT_IS_PLAY_ENABLED = 13
        const val SLOT_PUT_IS_STOP_ENABLED = 15
        const val SLOT_PUT_IS_PAUSE_ENABLED = 17
        const val SLOT_PUT_IS_PREVIOUS_ENABLED = 25
        const val SLOT_PUT_IS_NEXT_ENABLED = 27
        const val SLOT_ADD_BUTTON_PRESSED = 32
        const val SLOT_REMOVE_BUTTON_PRESSED = 33
    }
}

/**
 * Which interfaces the hand-built ButtonPressed handler admits to in QueryInterface. Its vtable only
 * has IUnknown's three slots plus Invoke, so it may only answer for interfaces with exactly that
 * shape: IUnknown, the delegate's own IID, and IAgileObject (a marker with no methods - the handler
 * is free-threaded, which tells COM not to marshal it). Anything else (IMarshal, IWeakReferenceSource,
 * IInspectable...) gets E_NOINTERFACE: answering with this object would make the caller jump into
 * Invoke or past the end of the vtable and crash.
 */
internal object ButtonPressedDelegate {
    private val IID_IUNKNOWN = guid("00000000-0000-0000-c000-000000000046")
    private val IID_IAGILE_OBJECT = guid("94ea2b94-e9cc-49e0-c0ff-ee64ca8f5b90")

    /**
     * TypedEventHandler<SystemMediaTransportControls, SystemMediaTransportControlsButtonPressedEventArgs>:
     * the WinRT parameterized-interface IID (UUIDv5 over the pinterface signature with the IIDs of
     * TypedEventHandler`2, ISystemMediaTransportControls and ...ButtonPressedEventArgs).
     */
    val IID_BUTTON_PRESSED_HANDLER: Guid.GUID = guid("0557e996-7b23-5bae-aa81-ea0d671143a4")

    fun answersQueryInterface(iid: Guid.GUID): Boolean =
        iid == IID_IUNKNOWN || iid == IID_IAGILE_OBJECT || iid == IID_BUTTON_PRESSED_HANDLER
}

// JNA callback shapes for the hand-built delegate (public so JNA's reflection can reach them).
fun interface ComQueryInterface : Callback { fun invoke(self: Pointer, iid: Pointer, out: Pointer): Int }
fun interface ComAddRef : Callback { fun invoke(self: Pointer): Int }
fun interface ComRelease : Callback { fun invoke(self: Pointer): Int }
fun interface ComEventInvoke : Callback { fun invoke(self: Pointer, sender: Pointer?, args: Pointer?): Int }
