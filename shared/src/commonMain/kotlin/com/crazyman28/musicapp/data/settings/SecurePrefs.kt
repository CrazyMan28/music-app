package com.crazyman28.musicapp.data.settings

/** The two API keys the user enters at runtime (Settings screen) plus a couple of small prefs
 * that need the same "never logged, never committed" treatment. Android stores these via
 * EncryptedSharedPreferences (see AndroidSecurePrefs); desktop's actual is added in Stage D. */
interface SecurePrefs {
    var mistralApiKey: String?
    var mistralModel: String
    var youtubeApiKey: String?
    var defaultPlaylistId: Long?

    /** The sync hub this device is paired with, including its device token (JSON). Never synced. */
    var syncConnectionJson: String?

    /** How far this device has read the hub's change log (JSON). Kept here, not in the database, so a
     * restored database (Android Auto Backup restores Room but not secure prefs) is noticed. */
    var syncCursorJson: String?
}

internal const val DEFAULT_MISTRAL_MODEL = "mistral-small-latest"
