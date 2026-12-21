@file:Suppress("FunctionName", "ktlint:standard:function-naming")

package com.crazyman28.musicapp.desktop.media.linux

import org.freedesktop.dbus.DBusPath
import org.freedesktop.dbus.annotations.DBusInterfaceName
import org.freedesktop.dbus.interfaces.DBusInterface

/*
 * The two MPRIS 2.2 interfaces MusicApp implements. dbus-java maps Kotlin member names straight to
 * D-Bus member names, which is why these are capitalised. Properties are served through
 * org.freedesktop.DBus.Properties by MprisServer rather than declared here.
 * Spec: https://specifications.freedesktop.org/mpris-spec/latest/
 */

@DBusInterfaceName("org.mpris.MediaPlayer2")
interface MediaPlayer2 : DBusInterface {
    fun Raise()

    fun Quit()
}

@DBusInterfaceName("org.mpris.MediaPlayer2.Player")
interface MediaPlayer2Player : DBusInterface {
    fun Next()

    fun Previous()

    fun Pause()

    fun PlayPause()

    fun Stop()

    fun Play()

    /** Seeks by [offset] microseconds from the current position. */
    fun Seek(offset: Long)

    /** Seeks to [position] microseconds, if [trackId] is still the current track. */
    fun SetPosition(trackId: DBusPath, position: Long)

    fun OpenUri(uri: String)
}
