package com.crazyman28.musicapp.data.settings

import com.crazyman28.musicapp.util.ensureOwnerOnlyDirectory
import com.crazyman28.musicapp.util.writeOwnerOnly
import java.io.File
import java.nio.file.AtomicMoveNotSupportedException
import java.nio.file.Files
import java.nio.file.StandardCopyOption
import java.security.MessageDigest
import java.security.SecureRandom
import java.util.Properties
import javax.crypto.Cipher
import javax.crypto.spec.GCMParameterSpec
import javax.crypto.spec.SecretKeySpec

/**
 * AES-GCM encrypted local file, keyed from a machine-bound value (no OS credential-manager
 * dependency, works on any Windows machine without extra native bindings). This is the
 * documented fallback from the project plan for Windows secrets storage - Android's actual
 * still uses Keystore-backed EncryptedSharedPreferences, which is the stronger option there.
 */
class DesktopSecurePrefs(
    private val storageDir: File,
) : SecurePrefs {
    private val file = File(storageDir, "secure_prefs.enc")
    private val key: SecretKeySpec by lazy { deriveKey() }
    private val props: Properties by lazy { load() }

    override var mistralApiKey: String?
        get() = props.getProperty(KEY_MISTRAL)?.takeIf { it.isNotBlank() }
        set(value) = set(KEY_MISTRAL, value)

    override var mistralModel: String
        get() = props.getProperty(KEY_MISTRAL_MODEL)?.takeIf { it.isNotBlank() } ?: DEFAULT_MISTRAL_MODEL
        set(value) = set(KEY_MISTRAL_MODEL, value)

    override var youtubeApiKey: String?
        get() = props.getProperty(KEY_YOUTUBE)?.takeIf { it.isNotBlank() }
        set(value) = set(KEY_YOUTUBE, value)

    override var openRouterApiKey: String?
        get() = props.getProperty(KEY_OPENROUTER)?.takeIf { it.isNotBlank() }
        set(value) = set(KEY_OPENROUTER, value)

    override var openRouterModel: String?
        get() = props.getProperty(KEY_OPENROUTER_MODEL)?.takeIf { it.isNotBlank() }
        set(value) = set(KEY_OPENROUTER_MODEL, value)

    override var localServerUrl: String
        get() = props.getProperty(KEY_LOCAL_SERVER_URL)?.takeIf { it.isNotBlank() } ?: DEFAULT_LOCAL_SERVER_URL
        set(value) = set(KEY_LOCAL_SERVER_URL, value)

    override var localServerModel: String?
        get() = props.getProperty(KEY_LOCAL_SERVER_MODEL)?.takeIf { it.isNotBlank() }
        set(value) = set(KEY_LOCAL_SERVER_MODEL, value)

    override var defaultPlaylistId: Long?
        get() = props.getProperty(KEY_DEFAULT_PLAYLIST)?.toLongOrNull()
        set(value) = set(KEY_DEFAULT_PLAYLIST, value?.toString())

    override var syncConnectionJson: String?
        get() = props.getProperty(KEY_SYNC_CONNECTION)?.takeIf { it.isNotBlank() }
        set(value) = set(KEY_SYNC_CONNECTION, value)

    override var syncCursorJson: String?
        get() = props.getProperty(KEY_SYNC_CURSOR)?.takeIf { it.isNotBlank() }
        set(value) = set(KEY_SYNC_CURSOR, value)

    /**
     * Several threads write here: the UI saves API keys while sync saves its cursor from a background thread. One
     * lock makes every change-and-save one step, so no two saves interleave and none is lost.
     */
    private val writeLock = Any()

    private fun set(key: String, value: String?) = synchronized(writeLock) {
        if (value.isNullOrBlank()) props.remove(key) else props.setProperty(key, value)
        save()
    }

    private fun load(): Properties {
        val props = Properties()
        val bytes = file.takeIf { it.isFile }?.readBytes() ?: return props
        val decrypted = runCatching { decrypt(bytes) }.getOrNull() ?: return props
        decrypted.inputStream().use { props.load(it) }
        return props
    }

    private fun save() {
        storageDir.ensureOwnerOnlyDirectory()
        val out = java.io.ByteArrayOutputStream()
        props.store(out, null)
        // Write beside it and swap: a crash or kill part-way leaves the previous complete file, never a
        // half-written one that would fail to decrypt and silently drop every key and the sync credentials.
        val temp = File(storageDir, "secure_prefs.enc.tmp")
        temp.writeOwnerOnly(encrypt(out.toByteArray()))
        try {
            Files.move(temp.toPath(), file.toPath(), StandardCopyOption.ATOMIC_MOVE, StandardCopyOption.REPLACE_EXISTING)
        } catch (_: AtomicMoveNotSupportedException) {
            Files.move(temp.toPath(), file.toPath(), StandardCopyOption.REPLACE_EXISTING)
        }
    }

    private fun encrypt(plain: ByteArray): ByteArray {
        val iv = ByteArray(IV_LENGTH).also { SecureRandom().nextBytes(it) }
        val cipher = Cipher.getInstance("AES/GCM/NoPadding")
        cipher.init(Cipher.ENCRYPT_MODE, key, GCMParameterSpec(GCM_TAG_BITS, iv))
        return iv + cipher.doFinal(plain)
    }

    private fun decrypt(data: ByteArray): ByteArray {
        val iv = data.copyOfRange(0, IV_LENGTH)
        val cipherText = data.copyOfRange(IV_LENGTH, data.size)
        val cipher = Cipher.getInstance("AES/GCM/NoPadding")
        cipher.init(Cipher.DECRYPT_MODE, key, GCMParameterSpec(GCM_TAG_BITS, iv))
        return cipher.doFinal(cipherText)
    }

    /** Key material is a random value generated once and kept in its own file next to the
     * encrypted data - protects against casual inspection of the prefs file, not against
     * someone with access to the machine's file system. Good enough for a personal API key;
     * a future pass could move this behind Windows DPAPI for OS-level protection. */
    private fun deriveKey(): SecretKeySpec {
        val keyFile = File(storageDir, "secure_prefs.key")
        val seed = if (keyFile.isFile) {
            keyFile.readBytes()
        } else {
            storageDir.ensureOwnerOnlyDirectory()
            ByteArray(32).also { SecureRandom().nextBytes(it) }.also { keyFile.writeOwnerOnly(it) }
        }
        val digest = MessageDigest.getInstance("SHA-256").digest(seed)
        return SecretKeySpec(digest, "AES")
    }

    private companion object {
        const val KEY_MISTRAL = "mistral_api_key"
        const val KEY_MISTRAL_MODEL = "mistral_model"
        const val KEY_YOUTUBE = "youtube_api_key"
        const val KEY_OPENROUTER = "openrouter_api_key"
        const val KEY_OPENROUTER_MODEL = "openrouter_model"
        const val KEY_LOCAL_SERVER_URL = "local_server_url"
        const val KEY_LOCAL_SERVER_MODEL = "local_server_model"
        const val KEY_DEFAULT_PLAYLIST = "default_playlist_id"
        const val KEY_SYNC_CONNECTION = "sync_connection"
        const val KEY_SYNC_CURSOR = "sync_cursor"
        const val DEFAULT_MISTRAL_MODEL = "mistral-small-latest"
        const val IV_LENGTH = 12
        const val GCM_TAG_BITS = 128
    }
}
