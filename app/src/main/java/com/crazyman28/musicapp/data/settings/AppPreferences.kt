package com.crazyman28.musicapp.data.settings

import android.content.Context
import android.content.SharedPreferences
import dagger.hilt.android.qualifiers.ApplicationContext
import javax.inject.Inject
import javax.inject.Singleton
import kotlinx.coroutines.flow.MutableStateFlow
import kotlinx.coroutines.flow.StateFlow
import kotlinx.coroutines.flow.asStateFlow

enum class LibrarySort(val label: String) {
    RECENT("Recently added"),
    TITLE("Title"),
    ARTIST("Artist"),
}

/**
 * Non-secret UI preferences (recent searches, sort order, appearance, dismissed download
 * cards). API keys stay in [SecurePrefs]; nothing here is sensitive.
 */
@Singleton
class AppPreferences @Inject constructor(
    @ApplicationContext context: Context,
) {
    private val prefs: SharedPreferences = context.getSharedPreferences("app_prefs", Context.MODE_PRIVATE)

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

    private val _dismissedDownloads = MutableStateFlow(prefs.getStringSet(KEY_DISMISSED_DOWNLOADS, emptySet()).orEmpty().toSet())
    val dismissedDownloads: StateFlow<Set<String>> = _dismissedDownloads.asStateFlow()

    var likedPlaylistId: Long?
        get() = prefs.getLong(KEY_LIKED_PLAYLIST, -1L).takeIf { it > 0L }
        set(value) = prefs.edit().putLong(KEY_LIKED_PLAYLIST, value ?: -1L).apply()

    fun addRecentSearch(query: String) = pushRecent(_recentSearches, KEY_RECENT_SEARCHES, query)
    fun removeRecentSearch(query: String) = removeRecent(_recentSearches, KEY_RECENT_SEARCHES, query)
    fun clearRecentSearches() = writeList(_recentSearches, KEY_RECENT_SEARCHES, emptyList())

    fun addRecentPrompt(prompt: String) = pushRecent(_recentPrompts, KEY_RECENT_PROMPTS, prompt)
    fun clearRecentPrompts() = writeList(_recentPrompts, KEY_RECENT_PROMPTS, emptyList())

    fun setLibrarySort(sort: LibrarySort) {
        prefs.edit().putString(KEY_LIBRARY_SORT, sort.name).apply()
        _librarySort.value = sort
    }

    fun setAccent(name: String) {
        prefs.edit().putString(KEY_ACCENT, name).apply()
        _accent.value = name
    }

    fun setArtworkBackdrop(enabled: Boolean) {
        prefs.edit().putBoolean(KEY_ARTWORK_BACKDROP, enabled).apply()
        _artworkBackdrop.value = enabled
    }

    fun dismissDownload(workId: String) {
        val updated = (_dismissedDownloads.value + workId).toList().takeLast(MAX_DISMISSED).toSet()
        prefs.edit().putStringSet(KEY_DISMISSED_DOWNLOADS, updated).apply()
        _dismissedDownloads.value = updated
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
        prefs.edit().putString(key, values.joinToString(SEPARATOR)).apply()
        flow.value = values
    }

    private fun readList(key: String): List<String> =
        prefs.getString(key, null)?.split(SEPARATOR)?.filter { it.isNotBlank() }.orEmpty()

    private companion object {
        const val SEPARATOR = "\u001F" // unit separator - can't be typed into a text field
        const val MAX_RECENTS = 8
        const val MAX_DISMISSED = 200
        const val KEY_RECENT_SEARCHES = "recent_searches"
        const val KEY_RECENT_PROMPTS = "recent_prompts"
        const val KEY_LIBRARY_SORT = "library_sort"
        const val KEY_ACCENT = "accent"
        const val KEY_ARTWORK_BACKDROP = "artwork_backdrop"
        const val KEY_DISMISSED_DOWNLOADS = "dismissed_downloads"
        const val KEY_LIKED_PLAYLIST = "liked_playlist_id"
    }
}
