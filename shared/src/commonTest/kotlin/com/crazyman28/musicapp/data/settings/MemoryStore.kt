package com.crazyman28.musicapp.data.settings

/** A [KeyValueStore] in memory, standing in for SharedPreferences / java.util.prefs in tests. */
internal class MemoryStore : KeyValueStore {
    val values = mutableMapOf<String, Any?>()

    override fun getString(key: String, default: String?): String? = values[key] as String? ?: default
    override fun putString(key: String, value: String?) {
        if (value == null) values.remove(key) else values[key] = value
    }
    override fun getBoolean(key: String, default: Boolean): Boolean = values[key] as Boolean? ?: default
    override fun putBoolean(key: String, value: Boolean) { values[key] = value }
    override fun getLong(key: String, default: Long): Long = values[key] as Long? ?: default
    override fun putLong(key: String, value: Long) { values[key] = value }
}
