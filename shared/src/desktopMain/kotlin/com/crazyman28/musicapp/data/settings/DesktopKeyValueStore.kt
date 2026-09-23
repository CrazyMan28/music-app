package com.crazyman28.musicapp.data.settings

import java.util.prefs.Preferences

class DesktopKeyValueStore : KeyValueStore {
    private val prefs = Preferences.userRoot().node("com/crazyman28/musicapp")

    override fun getString(key: String, default: String?): String? = prefs.get(key, default)
    override fun putString(key: String, value: String?) { if (value == null) prefs.remove(key) else prefs.put(key, value) }
    override fun getBoolean(key: String, default: Boolean): Boolean = prefs.getBoolean(key, default)
    override fun putBoolean(key: String, value: Boolean) { prefs.putBoolean(key, value) }
    override fun getLong(key: String, default: Long): Long = prefs.getLong(key, default)
    override fun putLong(key: String, value: Long) { prefs.putLong(key, value) }
}
