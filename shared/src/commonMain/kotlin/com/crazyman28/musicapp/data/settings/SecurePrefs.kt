package com.crazyman28.musicapp.data.settings

/** The two API keys the user enters at runtime (Settings screen) plus a couple of small prefs
 * that need the same "never logged, never committed" treatment. Android stores these via
 * EncryptedSharedPreferences (see AndroidSecurePrefs); desktop's actual is added in Stage D. */
interface SecurePrefs {
    var mistralApiKey: String?
    var mistralModel: String
    var youtubeApiKey: String?
    var defaultPlaylistId: Long?
}

internal const val DEFAULT_MISTRAL_MODEL = "mistral-small-latest"
