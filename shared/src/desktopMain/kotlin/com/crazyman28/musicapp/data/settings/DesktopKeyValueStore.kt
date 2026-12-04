package com.crazyman28.musicapp.data.settings

import java.util.prefs.Preferences

class DesktopKeyValueStore : KeyValueStore {
    private val prefs = Preferences.userRoot().node("com/crazyman28/musicapp")

    override fun getString(key: String, default: String?): String? = prefs.get(key, default)
    override fun putString(key: String, value: String?) = write { if (value == null) prefs.remove(key) else prefs.put(key, value) }
    override fun getBoolean(key: String, default: Boolean): Boolean = prefs.getBoolean(key, default)
    override fun putBoolean(key: String, value: Boolean) = write { prefs.putBoolean(key, value) }
    override fun getLong(key: String, default: Long): Long = prefs.getLong(key, default)
    override fun putLong(key: String, value: Long) = write { prefs.putLong(key, value) }

    /**
     * Windows keeps these in the registry, which is durable immediately. On Linux and macOS
     * java.util.prefs only syncs to its backing file every 30 seconds, so a hard kill would lose
     * recent writes (the liked playlist, sync flags). Flush after every write; failing to flush
     * must never break the setting that was just stored in memory.
     */
    private inline fun write(block: () -> Unit) {
        block()
        runCatching { prefs.flush() }
    }
}
