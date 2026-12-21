package com.crazyman28.musicapp.data.settings

import android.content.Context
import android.content.SharedPreferences
import androidx.security.crypto.EncryptedSharedPreferences
import androidx.security.crypto.MasterKey

/** Wraps EncryptedSharedPreferences - Android's Keystore-backed secure key-value store. */
class AndroidSecurePrefs(
    context: Context,
) : SecurePrefs {
    private val masterKey = MasterKey.Builder(context)
        .setKeyScheme(MasterKey.KeyScheme.AES256_GCM)
        .build()

    private val prefs: SharedPreferences = EncryptedSharedPreferences.create(
        context,
        "secure_prefs",
        masterKey,
        EncryptedSharedPreferences.PrefKeyEncryptionScheme.AES256_SIV,
        EncryptedSharedPreferences.PrefValueEncryptionScheme.AES256_GCM,
    )

    override var mistralApiKey: String?
        get() = prefs.getString(KEY_MISTRAL, null)?.takeIf { it.isNotBlank() }
        set(value) = prefs.edit().putString(KEY_MISTRAL, value).apply()

    override var mistralModel: String
        get() = prefs.getString(KEY_MISTRAL_MODEL, null)?.takeIf { it.isNotBlank() } ?: DEFAULT_MISTRAL_MODEL
        set(value) = prefs.edit().putString(KEY_MISTRAL_MODEL, value).apply()

    override var youtubeApiKey: String?
        get() = prefs.getString(KEY_YOUTUBE, null)?.takeIf { it.isNotBlank() }
        set(value) = prefs.edit().putString(KEY_YOUTUBE, value).apply()

    override var openRouterApiKey: String?
        get() = prefs.getString(KEY_OPENROUTER, null)?.takeIf { it.isNotBlank() }
        set(value) = prefs.edit().putString(KEY_OPENROUTER, value).apply()

    override var openRouterModel: String?
        get() = prefs.getString(KEY_OPENROUTER_MODEL, null)?.takeIf { it.isNotBlank() }
        set(value) = prefs.edit().putString(KEY_OPENROUTER_MODEL, value).apply()

    override var localServerUrl: String
        get() = prefs.getString(KEY_LOCAL_SERVER_URL, null)?.takeIf { it.isNotBlank() } ?: DEFAULT_LOCAL_SERVER_URL
        set(value) = prefs.edit().putString(KEY_LOCAL_SERVER_URL, value).apply()

    override var localServerModel: String?
        get() = prefs.getString(KEY_LOCAL_SERVER_MODEL, null)?.takeIf { it.isNotBlank() }
        set(value) = prefs.edit().putString(KEY_LOCAL_SERVER_MODEL, value).apply()

    override var defaultPlaylistId: Long?
        get() = prefs.getLong(KEY_DEFAULT_PLAYLIST, -1L).takeIf { it >= 0L }
        set(value) = prefs.edit().putLong(KEY_DEFAULT_PLAYLIST, value ?: -1L).apply()

    override var syncConnectionJson: String?
        get() = prefs.getString(KEY_SYNC_CONNECTION, null)?.takeIf { it.isNotBlank() }
        set(value) = prefs.edit().putString(KEY_SYNC_CONNECTION, value).apply()

    override var syncCursorJson: String?
        get() = prefs.getString(KEY_SYNC_CURSOR, null)?.takeIf { it.isNotBlank() }
        set(value) = prefs.edit().putString(KEY_SYNC_CURSOR, value).apply()

    private companion object {
        const val KEY_SYNC_CONNECTION = "sync_connection"
        const val KEY_SYNC_CURSOR = "sync_cursor"
        const val KEY_MISTRAL = "mistral_api_key"
        const val KEY_MISTRAL_MODEL = "mistral_model"
        const val KEY_YOUTUBE = "youtube_api_key"
        const val KEY_OPENROUTER = "openrouter_api_key"
        const val KEY_OPENROUTER_MODEL = "openrouter_model"
        const val KEY_LOCAL_SERVER_URL = "local_server_url"
        const val KEY_LOCAL_SERVER_MODEL = "local_server_model"
        const val KEY_DEFAULT_PLAYLIST = "default_playlist_id"
    }
}
