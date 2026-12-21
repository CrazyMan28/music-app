// androidx.security-crypto is deprecated with no drop-in successor; the app's API keys use the same
// store (AndroidSecurePrefs), and the token belongs with them. Migrating both is a separate change.
@file:Suppress("DEPRECATION")

package com.crazyman28.musicapp.presence

import android.content.Context
import android.content.SharedPreferences
import androidx.security.crypto.EncryptedSharedPreferences
import androidx.security.crypto.MasterKey

/** Where this device keeps its Discord sign-in. It never syncs and is never logged. */
interface DiscordTokenStore {
    fun load(): DiscordTokens?
    fun save(tokens: DiscordTokens)
    fun clear()
}

/** Keystore-encrypted, like the app's API keys, in its own file so it can't be swept up with anything else. */
class AndroidDiscordTokenStore(context: Context) : DiscordTokenStore {
    private val prefs: SharedPreferences by lazy {
        EncryptedSharedPreferences.create(
            context,
            "discord_tokens",
            MasterKey.Builder(context).setKeyScheme(MasterKey.KeyScheme.AES256_GCM).build(),
            EncryptedSharedPreferences.PrefKeyEncryptionScheme.AES256_SIV,
            EncryptedSharedPreferences.PrefValueEncryptionScheme.AES256_GCM,
        )
    }

    override fun load(): DiscordTokens? {
        val access = prefs.getString(KEY_ACCESS, null)?.takeIf { it.isNotBlank() } ?: return null
        val refresh = prefs.getString(KEY_REFRESH, null)?.takeIf { it.isNotBlank() } ?: return null
        return DiscordTokens(access, refresh, prefs.getLong(KEY_EXPIRES, 0L))
    }

    override fun save(tokens: DiscordTokens) {
        prefs.edit()
            .putString(KEY_ACCESS, tokens.accessToken)
            .putString(KEY_REFRESH, tokens.refreshToken)
            .putLong(KEY_EXPIRES, tokens.expiresAtMs)
            .apply()
    }

    override fun clear() {
        prefs.edit().clear().apply()
    }

    private companion object {
        const val KEY_ACCESS = "access_token"
        const val KEY_REFRESH = "refresh_token"
        const val KEY_EXPIRES = "expires_at"
    }
}
