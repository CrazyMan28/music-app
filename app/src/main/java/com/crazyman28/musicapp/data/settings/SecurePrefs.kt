package com.crazyman28.musicapp.data.settings

import android.content.Context
import android.content.SharedPreferences
import androidx.security.crypto.EncryptedSharedPreferences
import androidx.security.crypto.MasterKey
import dagger.hilt.android.qualifiers.ApplicationContext
import javax.inject.Inject
import javax.inject.Singleton

/**
 * Wraps EncryptedSharedPreferences for the two API keys the user enters at runtime
 * (Settings screen). Never hardcoded, never committed, never logged.
 */
@Singleton
class SecurePrefs @Inject constructor(
    @ApplicationContext context: Context,
) {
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

    var mistralApiKey: String?
        get() = prefs.getString(KEY_MISTRAL, null)?.takeIf { it.isNotBlank() }
        set(value) = prefs.edit().putString(KEY_MISTRAL, value).apply()

    var mistralModel: String
        get() = prefs.getString(KEY_MISTRAL_MODEL, null)?.takeIf { it.isNotBlank() } ?: DEFAULT_MISTRAL_MODEL
        set(value) = prefs.edit().putString(KEY_MISTRAL_MODEL, value).apply()

    var youtubeApiKey: String?
        get() = prefs.getString(KEY_YOUTUBE, null)?.takeIf { it.isNotBlank() }
        set(value) = prefs.edit().putString(KEY_YOUTUBE, value).apply()

    var defaultPlaylistId: Long?
        get() = prefs.getLong(KEY_DEFAULT_PLAYLIST, -1L).takeIf { it >= 0L }
        set(value) = prefs.edit().putLong(KEY_DEFAULT_PLAYLIST, value ?: -1L).apply()

    private companion object {
        const val KEY_MISTRAL = "mistral_api_key"
        const val KEY_MISTRAL_MODEL = "mistral_model"
        const val KEY_YOUTUBE = "youtube_api_key"
        const val KEY_DEFAULT_PLAYLIST = "default_playlist_id"
        const val DEFAULT_MISTRAL_MODEL = "mistral-small-latest"
    }
}
