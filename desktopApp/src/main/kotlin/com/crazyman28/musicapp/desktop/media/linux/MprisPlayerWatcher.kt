package com.crazyman28.musicapp.desktop.media.linux

import com.crazyman28.musicapp.desktop.media.MprisMetadata
import org.freedesktop.dbus.DBusPath
import org.freedesktop.dbus.connections.impl.DBusConnection
import org.freedesktop.dbus.interfaces.DBus
import org.freedesktop.dbus.interfaces.Properties
import org.freedesktop.dbus.types.Variant

/**
 * Looks at the other MPRIS players on the session bus (Spotify, browsers playing YouTube, VLC...)
 * and reports which of them are playing, for [com.crazyman28.musicapp.desktop.media.OtherAudioPauseDecider].
 *
 * Polling rather than PropertiesChanged signals: the decider needs repeated samples to tell a
 * sustained "Playing" from a blip anyway, and polling cannot miss a player that was already
 * playing when we connected.
 *
 * Proxies are left out. `playerctld` (common on sway/Hyprland) and bluez's `mpris-proxy` publish
 * a player of their own that mirrors another one - usually the most recently active player, which
 * is MusicApp itself - so it turns "Playing" at the same moment we do and would pause us a second
 * after every play. They are skipped by name ([isProxy]), and any player whose current track
 * mirrors ours ([mirrors], via [ownMetadata]) is skipped too, for proxies we don't know by name.
 */
class MprisPlayerWatcher(
    private val connection: DBusConnection,
    /** What we publish as `Metadata` right now, to spot proxies that mirror us; null skips the check. */
    private val ownMetadata: () -> Map<String, Any>? = { null },
    private val ownBusName: () -> String?,
) {
    private val bus: DBus by lazy { connection.getRemoteObject("org.freedesktop.DBus", "/org/freedesktop/DBus", DBus::class.java) }

    /** Bus name to "is playing" for every other MPRIS player right now. Never throws. */
    fun sample(): Map<String, Boolean> {
        val names = runCatching { bus.ListNames().toList() }.getOrElse { return emptyMap() }
        val own = ownBusName()
        val ours = runCatching { ownMetadata() }.getOrNull()
        return names
            .filter { it.startsWith(PREFIX) && it != own && !isProxy(it) }
            .mapNotNull { name ->
                runCatching {
                    val props = connection.getRemoteObject(name, MprisServer.OBJECT_PATH, Properties::class.java)
                    if (ours != null) {
                        val theirs = props.Get<Any>(MprisServer.PLAYER_INTERFACE, "Metadata") as? Map<*, *>
                        if (theirs != null && mirrors(ours, theirs.entries.associate { (k, v) -> k.toString() to v })) return@runCatching null
                    }
                    val status = props.Get<Any>(MprisServer.PLAYER_INTERFACE, "PlaybackStatus")
                    name to (status?.toString() == "Playing")
                }.getOrNull()
            }
            .toMap()
    }

    companion object {
        private const val PREFIX = "org.mpris.MediaPlayer2."
        private val PROXIES = listOf("playerctld", "mpris-proxy")

        /** Players that only re-publish another player: `playerctld`, `mpris-proxy` (and their `.instance` names). */
        fun isProxy(busName: String): Boolean {
            if (!busName.startsWith(PREFIX)) return false
            val player = busName.removePrefix(PREFIX)
            return PROXIES.any { player == it || player.startsWith("$it.") }
        }

        /**
         * Whether [other]'s `Metadata` shows our current track: the same `mpris:trackid`, or the same
         * title and artists. Values may still be wrapped in D-Bus variants / object paths.
         */
        fun mirrors(own: Map<String, Any>, other: Map<String, Any?>): Boolean {
            val ownTrack = plain(own[TRACK_ID])
            if (ownTrack == null || ownTrack == MprisMetadata.NO_TRACK) return false
            if (ownTrack == plain(other[TRACK_ID])) return true
            val ownTitle = plain(own[TITLE]) ?: return false
            return ownTitle == plain(other[TITLE]) && plain(own[ARTIST]) == plain(other[ARTIST])
        }

        private const val TRACK_ID = "mpris:trackid"
        private const val TITLE = "xesam:title"
        private const val ARTIST = "xesam:artist"

        /** A comparable string for a metadata value: variants unwrapped, paths as text, lists joined. */
        private fun plain(value: Any?): String? = when (value) {
            null -> null
            is Variant<*> -> plain(value.value)
            is DBusPath -> value.path
            is Collection<*> -> value.mapNotNull(::plain).joinToString("\u0000")
            is Array<*> -> value.mapNotNull(::plain).joinToString("\u0000")
            else -> value.toString()
        }
    }
}
