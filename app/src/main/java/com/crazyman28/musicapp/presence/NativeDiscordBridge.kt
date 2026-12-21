package com.crazyman28.musicapp.presence

import android.app.Activity
import android.util.Log
import androidx.annotation.Keep
import com.crazyman28.musicapp.BuildConfig

/**
 * [DiscordBridge] over JNI into Discord's C++ Social SDK (app/src/discordSdk/cpp). Only builds that
 * were given the SDK contain the native library; [loadOrNull] returns null everywhere else.
 *
 * All calls and callbacks happen on the transport's SDK thread (see [DiscordBridge]), so the pending
 * callback table needs no locking.
 */
@Keep
internal class NativeDiscordBridge private constructor() : DiscordBridge {
    private var onStatus: ((Int, String?) -> Unit)? = null
    private var applicationId = 0L
    private var nextId = 1L
    private val pending = HashMap<Long, (Boolean, Array<String>?, String?) -> Unit>()

    override fun start(applicationId: Long, onStatus: (status: Int, error: String?) -> Unit) {
        this.applicationId = applicationId
        this.onStatus = onStatus
        nativeStart(applicationId)
    }

    override fun runCallbacks() = nativeRunCallbacks()

    override fun authorize(done: (Result<AuthorizationCode>) -> Unit) {
        nativeAuthorize(register { ok, values, error ->
            done(
                if (ok && values != null && values.size == 3) Result.success(AuthorizationCode(values[0], values[1], values[2]))
                else Result.failure(failure(values, error ?: "sign-in failed")),
            )
        }, applicationId)
    }

    override fun exchangeCode(applicationId: Long, code: AuthorizationCode, done: (Result<DiscordTokens>) -> Unit) {
        nativeGetToken(register(tokenCallback(done)), applicationId, code.code, code.codeVerifier, code.redirectUri)
    }

    override fun refreshToken(applicationId: Long, refreshToken: String, done: (Result<DiscordTokens>) -> Unit) {
        nativeRefreshToken(register(tokenCallback(done)), applicationId, refreshToken)
    }

    override fun updateToken(accessToken: String, done: (Result<Unit>) -> Unit) {
        nativeUpdateToken(register(unitCallback(done)), accessToken)
    }

    override fun connect() = nativeConnect()

    override fun disconnect() = nativeDisconnect()

    override fun currentUserName(): String? = nativeCurrentUserName()?.takeIf { it.isNotBlank() }

    override fun updateRichPresence(activity: ListeningActivity, done: (Result<Unit>) -> Unit) {
        val art = activity.artworkUrl
        nativeUpdatePresence(
            register(unitCallback(done)),
            activity.title,
            activity.artist,
            art ?: LOGO_ASSET,
            activity.title,
            if (art != null) LOGO_ASSET else null,
            if (art != null) "MusicApp" else null,
            activity.startedAtMs ?: 0L,
            activity.endsAtMs ?: 0L,
        )
    }

    override fun clearRichPresence() = nativeClearPresence()

    override fun release() {
        nativeRelease()
        // Anything still waiting will never be answered now.
        val waiting = pending.values.toList()
        pending.clear()
        waiting.forEach { it(false, null, "Discord was closed") }
    }

    /** Called by the native side, on the SDK thread, from inside runCallbacks. */
    @Keep
    fun onNativeStatus(status: Int, error: String?) {
        onStatus?.invoke(status, error)
    }

    /** Called by the native side when the request [id] finished. */
    @Keep
    fun onNativeResult(id: Long, ok: Boolean, values: Array<String>?, error: String?) {
        pending.remove(id)?.invoke(ok, values, error)
    }

    private fun register(callback: (Boolean, Array<String>?, String?) -> Unit): Long {
        val id = nextId++
        pending[id] = callback
        return id
    }

    private fun tokenCallback(done: (Result<DiscordTokens>) -> Unit): (Boolean, Array<String>?, String?) -> Unit = { ok, values, error ->
        val expiresInSeconds = values?.getOrNull(2)?.toLongOrNull()
        done(
            if (ok && values != null && values.size == 3 && expiresInSeconds != null && expiresInSeconds > 0) {
                Result.success(DiscordTokens(values[0], values[1], System.currentTimeMillis() + expiresInSeconds * 1000))
            } else {
                Result.failure(failure(values, error ?: "no token"))
            },
        )
    }

    private fun unitCallback(done: (Result<Unit>) -> Unit): (Boolean, Array<String>?, String?) -> Unit = { ok, values, error ->
        done(if (ok) Result.success(Unit) else Result.failure(failure(values, error ?: "failed")))
    }

    /** On failure the native side sends {"retryable"} when Discord says trying again may work. */
    private fun failure(values: Array<String>?, message: String) =
        DiscordBridgeException(message, retryable = values?.contains("retryable") == true)

    private external fun nativeStart(applicationId: Long)
    private external fun nativeRunCallbacks()
    private external fun nativeAuthorize(id: Long, applicationId: Long)
    private external fun nativeGetToken(id: Long, applicationId: Long, code: String, codeVerifier: String, redirectUri: String)
    private external fun nativeRefreshToken(id: Long, applicationId: Long, refreshToken: String)
    private external fun nativeUpdateToken(id: Long, accessToken: String)
    private external fun nativeConnect()
    private external fun nativeDisconnect()
    private external fun nativeCurrentUserName(): String?
    private external fun nativeUpdatePresence(
        id: Long,
        details: String,
        state: String,
        largeImage: String,
        largeText: String,
        smallImage: String?,
        smallText: String?,
        startMs: Long,
        endMs: Long,
    )
    private external fun nativeClearPresence()
    private external fun nativeRelease()

    companion object {
        private const val TAG = "DiscordPresence"

        /** The Rich Presence art asset uploaded in the Developer Portal (docs/discord-setup.md). */
        const val LOGO_ASSET = "musicapp_logo"

        /** The bridge, or null when this build has no Discord SDK or its native code won't load on this phone. */
        fun loadOrNull(): DiscordBridge? {
            if (!BuildConfig.DISCORD_SDK) return null
            return try {
                System.loadLibrary("musicapp_discord")
                NativeDiscordBridge()
            } catch (t: Throwable) {
                Log.w(TAG, "Discord's SDK couldn't be loaded; sharing to Discord is off", t)
                null
            }
        }

        /**
         * The SDK's sign-in needs the visible activity. Called from MainActivity.onCreate. Reflection,
         * so this file compiles without the SDK; it does nothing in builds that don't have it.
         */
        fun attachActivity(activity: Activity) {
            if (!BuildConfig.DISCORD_SDK) return
            try {
                val init = Class.forName("com.discord.socialsdk.DiscordSocialSdkInit")
                val method = init.getMethod("setEngineActivity", Activity::class.java)
                // A Java static, or a Kotlin object's member: try the static call first, then INSTANCE.
                val receiver = if (java.lang.reflect.Modifier.isStatic(method.modifiers)) null else init.getField("INSTANCE").get(null)
                method.invoke(receiver, activity)
            } catch (t: Throwable) {
                Log.w(TAG, "Couldn't hand the activity to Discord's SDK", t)
            }
        }
    }
}
