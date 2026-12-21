package com.crazyman28.musicapp.desktop.media.linux

import org.freedesktop.dbus.connections.impl.DBusConnection
import org.freedesktop.dbus.interfaces.DBus
import org.freedesktop.dbus.interfaces.Properties

/**
 * Looks at the other MPRIS players on the session bus (Spotify, browsers playing YouTube, VLC...)
 * and reports which of them are playing, for [com.crazyman28.musicapp.desktop.media.OtherAudioPauseDecider].
 *
 * Polling rather than PropertiesChanged signals: the decider needs repeated samples to tell a
 * sustained "Playing" from a blip anyway, and polling cannot miss a player that was already
 * playing when we connected.
 */
class MprisPlayerWatcher(
    private val connection: DBusConnection,
    private val ownBusName: () -> String?,
) {
    private val bus: DBus by lazy { connection.getRemoteObject("org.freedesktop.DBus", "/org/freedesktop/DBus", DBus::class.java) }

    /** Bus name to "is playing" for every other MPRIS player right now. Never throws. */
    fun sample(): Map<String, Boolean> {
        val names = runCatching { bus.ListNames().toList() }.getOrElse { return emptyMap() }
        val own = ownBusName()
        return names
            .filter { it.startsWith(PREFIX) && it != own }
            .mapNotNull { name ->
                runCatching {
                    val props = connection.getRemoteObject(name, MprisServer.OBJECT_PATH, Properties::class.java)
                    val status = props.Get<Any>(MprisServer.PLAYER_INTERFACE, "PlaybackStatus")
                    name to (status?.toString() == "Playing")
                }.getOrNull()
            }
            .toMap()
    }

    private companion object {
        const val PREFIX = "org.mpris.MediaPlayer2."
    }
}
