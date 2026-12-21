package com.crazyman28.musicapp.data.settings

/** In-memory [SecurePrefs] with the same defaults as the real stores. */
internal class InMemorySecurePrefs : SecurePrefs {
    override var mistralApiKey: String? = null
    override var mistralModel: String = DEFAULT_MISTRAL_MODEL
    override var youtubeApiKey: String? = null
    override var openRouterApiKey: String? = null
    override var openRouterModel: String? = null
    override var localServerUrl: String = DEFAULT_LOCAL_SERVER_URL
    override var localServerModel: String? = null
    override var defaultPlaylistId: Long? = null
    override var syncConnectionJson: String? = null
    override var syncCursorJson: String? = null
}

/** In-memory [KeyValueStore] for building a real [AppPreferences] in tests. */
internal class InMemoryKeyValueStore : KeyValueStore {
    private val values = HashMap<String, Any?>()
    override fun getString(key: String, default: String?): String? = values[key] as String? ?: default
    override fun putString(key: String, value: String?) { values[key] = value }
    override fun getBoolean(key: String, default: Boolean): Boolean = values[key] as Boolean? ?: default
    override fun putBoolean(key: String, value: Boolean) { values[key] = value }
    override fun getLong(key: String, default: Long): Long = values[key] as Long? ?: default
    override fun putLong(key: String, value: Long) { values[key] = value }
}
