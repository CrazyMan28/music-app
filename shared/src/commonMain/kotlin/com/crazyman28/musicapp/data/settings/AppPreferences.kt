package com.crazyman28.musicapp.data.settings

import kotlinx.coroutines.flow.MutableStateFlow
import kotlinx.coroutines.flow.StateFlow
import kotlinx.coroutines.flow.asStateFlow

enum class AiEngine(val label: String) {
    CLOUD("Cloud AI"),
    ON_DEVICE("On-device"),
    ;

    companion object {
        fun fromName(name: String?): AiEngine = entries.firstOrNull { it.name == name } ?: CLOUD
    }
}

/**
 * Light, dark, whatever the operating system is set to, or the original purple look. Light and dark
 * are neutral (white and gray / black and gray). Synced, like the accent; a device that doesn't know a
 * mode yet falls back to System.
 */
enum class ThemeMode(val label: String) {
    SYSTEM("System"),
    LIGHT("Light"),
    DARK("Dark"),
    PURPLE("Purple"),
    ;

    companion object {
        fun fromName(name: String?): ThemeMode = entries.firstOrNull { it.name == name } ?: SYSTEM
    }
}

enum class LibrarySort(val label: String) {
    RECENT("Recently added"),
    TITLE("Title"),
    ARTIST("Artist"),
}

/**
 * Non-secret UI preferences (recent searches, sort order, appearance, liked-songs playlist).
 * API keys stay in [SecurePrefs]; nothing here is sensitive.
 */
class AppPreferences(
    private val prefs: KeyValueStore,
) {

    private val _recentSearches = MutableStateFlow(readList(KEY_RECENT_SEARCHES))
    val recentSearches: StateFlow<List<String>> = _recentSearches.asStateFlow()

    private val _recentPrompts = MutableStateFlow(readList(KEY_RECENT_PROMPTS))
    val recentPrompts: StateFlow<List<String>> = _recentPrompts.asStateFlow()

    private val _librarySort = MutableStateFlow(
        LibrarySort.entries.firstOrNull { it.name == prefs.getString(KEY_LIBRARY_SORT, null) } ?: LibrarySort.RECENT,
    )
    val librarySort: StateFlow<LibrarySort> = _librarySort.asStateFlow()

    private val _accent = MutableStateFlow(prefs.getString(KEY_ACCENT, null))
    /** Name of the selected accent option (see ui.theme.AccentOption); null means default. */
    val accent: StateFlow<String?> = _accent.asStateFlow()

    private val _artworkBackdrop = MutableStateFlow(prefs.getBoolean(KEY_ARTWORK_BACKDROP, true))
    val artworkBackdrop: StateFlow<Boolean> = _artworkBackdrop.asStateFlow()

    private val _themeMode = MutableStateFlow(ThemeMode.fromName(prefs.getString(KEY_THEME_MODE, null)))
    val themeMode: StateFlow<ThemeMode> = _themeMode.asStateFlow()

    fun setThemeMode(mode: ThemeMode) {
        prefs.putString(KEY_THEME_MODE, mode.name)
        _themeMode.value = mode
    }

    private val _discordPresenceEnabled = MutableStateFlow(prefs.getBoolean(KEY_DISCORD_PRESENCE, false))
    /**
     * "Share what I'm listening to on Discord". Off by default: nothing is sent until the user turns it
     * on. Synced, so turning it off on one device turns it off everywhere.
     */
    val discordPresenceEnabled: StateFlow<Boolean> = _discordPresenceEnabled.asStateFlow()

    fun setDiscordPresenceEnabled(enabled: Boolean) {
        prefs.putBoolean(KEY_DISCORD_PRESENCE, enabled)
        _discordPresenceEnabled.value = enabled
    }

    private val _discordLinked = MutableStateFlow(prefs.getBoolean(KEY_DISCORD_LINKED, false))
    /** Whether the user pressed Connect Discord on this device. Local to this device, never synced. */
    val discordLinked: StateFlow<Boolean> = _discordLinked.asStateFlow()

    fun setDiscordLinked(linked: Boolean) {
        prefs.putBoolean(KEY_DISCORD_LINKED, linked)
        _discordLinked.value = linked
    }

    private val _aiEngine = MutableStateFlow(AiEngine.fromName(prefs.getString(KEY_AI_ENGINE, null)))
    /** Which AI powers Discover / Name that song: the [aiProvider] (cloud or local server), or a model on this phone. */
    val aiEngine: StateFlow<AiEngine> = _aiEngine.asStateFlow()

    fun setAiEngine(engine: AiEngine) {
        prefs.putString(KEY_AI_ENGINE, engine.name)
        _aiEngine.value = engine
    }

    private val _activeLocalModel = MutableStateFlow(prefs.getString(KEY_ACTIVE_LOCAL_MODEL, null))
    /** Id of the on-device model to use (a catalog id or an imported model's id). */
    val activeLocalModel: StateFlow<String?> = _activeLocalModel.asStateFlow()

    fun setActiveLocalModel(id: String?) {
        prefs.putString(KEY_ACTIVE_LOCAL_MODEL, id)
        _activeLocalModel.value = id
    }

    // ---- AI provider (device-specific, never synced) ----------------------------------------
    private val _aiProvider = MutableStateFlow(AiProvider.fromName(prefs.getString(KEY_AI_PROVIDER, null)))
    /** Which service the cloud engine talks to. Local to this device: each device has its own keys/server. */
    val aiProvider: StateFlow<AiProvider> = _aiProvider.asStateFlow()

    fun setAiProvider(provider: AiProvider) {
        prefs.putString(KEY_AI_PROVIDER, provider.name)
        _aiProvider.value = provider
    }

    private val _syncWifiOnly = MutableStateFlow(prefs.getBoolean(KEY_SYNC_WIFI_ONLY, true))
    /** Download synced audio only on an unmetered connection. Local to this device, never synced. */
    val syncWifiOnly: StateFlow<Boolean> = _syncWifiOnly.asStateFlow()

    fun setSyncWifiOnly(enabled: Boolean) {
        prefs.putBoolean(KEY_SYNC_WIFI_ONLY, enabled)
        _syncWifiOnly.value = enabled
    }

    private val _syncAuto = MutableStateFlow(prefs.getBoolean(KEY_SYNC_AUTO, true))
    /** Sync in the background whenever the library changes and on a timer. Local to this device, never synced. */
    val syncAuto: StateFlow<Boolean> = _syncAuto.asStateFlow()

    fun setSyncAuto(enabled: Boolean) {
        prefs.putBoolean(KEY_SYNC_AUTO, enabled)
        _syncAuto.value = enabled
    }

    var likedPlaylistId: Long?
        get() = prefs.getLong(KEY_LIKED_PLAYLIST, -1L).takeIf { it > 0L }
        set(value) = prefs.putLong(KEY_LIKED_PLAYLIST, value ?: -1L)

    /** Whether we've ever shown the system notification-permission dialog. */
    var notificationPermissionAsked: Boolean
        get() = prefs.getBoolean(KEY_NOTIFICATIONS_ASKED, false)
        set(value) = prefs.putBoolean(KEY_NOTIFICATIONS_ASKED, value)

    /** Replaces the whole list, as sync does when another device's list wins. */
    fun setRecentSearches(values: List<String>) = writeList(_recentSearches, KEY_RECENT_SEARCHES, values.take(MAX_RECENTS))

    fun setRecentPrompts(values: List<String>) = writeList(_recentPrompts, KEY_RECENT_PROMPTS, values.take(MAX_RECENTS))

    fun addRecentSearch(query: String) = pushRecent(_recentSearches, KEY_RECENT_SEARCHES, query)
    fun removeRecentSearch(query: String) = removeRecent(_recentSearches, KEY_RECENT_SEARCHES, query)
    fun clearRecentSearches() = writeList(_recentSearches, KEY_RECENT_SEARCHES, emptyList())

    fun addRecentPrompt(prompt: String) = pushRecent(_recentPrompts, KEY_RECENT_PROMPTS, prompt)
    fun clearRecentPrompts() = writeList(_recentPrompts, KEY_RECENT_PROMPTS, emptyList())

    fun setLibrarySort(sort: LibrarySort) {
        prefs.putString(KEY_LIBRARY_SORT, sort.name)
        _librarySort.value = sort
    }

    fun setAccent(name: String) {
        prefs.putString(KEY_ACCENT, name)
        _accent.value = name
    }

    fun setArtworkBackdrop(enabled: Boolean) {
        prefs.putBoolean(KEY_ARTWORK_BACKDROP, enabled)
        _artworkBackdrop.value = enabled
    }

    private fun pushRecent(flow: MutableStateFlow<List<String>>, key: String, value: String) {
        val trimmed = value.trim()
        if (trimmed.isBlank()) return
        val updated = (listOf(trimmed) + flow.value.filterNot { it.equals(trimmed, ignoreCase = true) }).take(MAX_RECENTS)
        writeList(flow, key, updated)
    }

    private fun removeRecent(flow: MutableStateFlow<List<String>>, key: String, value: String) =
        writeList(flow, key, flow.value - value)

    private fun writeList(flow: MutableStateFlow<List<String>>, key: String, values: List<String>) {
        prefs.putString(key, values.joinToString(SEPARATOR))
        flow.value = values
    }

    private fun readList(key: String): List<String> =
        prefs.getString(key, null)?.split(SEPARATOR)?.filter { it.isNotBlank() }.orEmpty()

    private companion object {
        const val SEPARATOR = "\u001F" // unit separator - can't be typed into a text field
        const val MAX_RECENTS = 8
        const val KEY_RECENT_SEARCHES = "recent_searches"
        const val KEY_RECENT_PROMPTS = "recent_prompts"
        const val KEY_LIBRARY_SORT = "library_sort"
        const val KEY_ACCENT = "accent"
        const val KEY_ARTWORK_BACKDROP = "artwork_backdrop"
        const val KEY_LIKED_PLAYLIST = "liked_playlist_id"
        const val KEY_NOTIFICATIONS_ASKED = "notifications_asked"
        const val KEY_AI_ENGINE = "ai_engine"
        const val KEY_ACTIVE_LOCAL_MODEL = "active_local_model"
        const val KEY_SYNC_WIFI_ONLY = "sync_wifi_only"
        const val KEY_SYNC_AUTO = "sync_auto"
        const val KEY_THEME_MODE = "theme_mode"
        const val KEY_DISCORD_PRESENCE = "discord_presence"
        const val KEY_DISCORD_LINKED = "discord_linked"
        const val KEY_AI_PROVIDER = "ai_provider"
    }
}
