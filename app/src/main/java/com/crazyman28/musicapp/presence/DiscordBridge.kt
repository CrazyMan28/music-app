package com.crazyman28.musicapp.presence

/**
 * The few Discord Social SDK calls Rich Presence needs, as plain Kotlin. [NativeDiscordBridge] is the
 * real one (JNI into Discord's C++ SDK); tests use a fake.
 *
 * Threading: the SDK is not thread safe. Every method, including [runCallbacks], is called from one
 * thread, and every callback is delivered on that thread from inside [runCallbacks].
 */
interface DiscordBridge {
    /** Creates the SDK client for [applicationId] and starts reporting connection changes to [onStatus]. */
    fun start(applicationId: Long, onStatus: (status: Int, error: String?) -> Unit)

    /** Lets the SDK deliver what has finished. Must be called regularly (a few times a second) while in use. */
    fun runCallbacks()

    /**
     * Starts Discord's sign-in (the Discord app, or a browser) with PKCE. [done] gets the authorization
     * code, the redirect it was sent to and the PKCE verifier [exchangeCode] needs, or an error.
     */
    fun authorize(done: (Result<AuthorizationCode>) -> Unit)

    fun exchangeCode(applicationId: Long, code: AuthorizationCode, done: (Result<DiscordTokens>) -> Unit)

    fun refreshToken(applicationId: Long, refreshToken: String, done: (Result<DiscordTokens>) -> Unit)

    /** Hands the SDK a bearer token. [connect] only works after this succeeded. */
    fun updateToken(accessToken: String, done: (Result<Unit>) -> Unit)

    fun connect()

    fun disconnect()

    /** The signed-in user's display name, once the client is ready. */
    fun currentUserName(): String?

    fun updateRichPresence(activity: ListeningActivity, done: (Result<Unit>) -> Unit)

    fun clearRichPresence()

    /** Frees the SDK client. The bridge can be [start]ed again afterwards. */
    fun release()

    /** Values of the SDK's `Client::Status`. */
    object Status {
        const val DISCONNECTED = 0
        const val CONNECTING = 1
        const val CONNECTED = 2
        const val READY = 3
        const val RECONNECTING = 4
        const val DISCONNECTING = 5
        const val HTTP_WAIT = 6
    }
}

data class AuthorizationCode(val code: String, val redirectUri: String, val codeVerifier: String) {
    override fun toString() = "AuthorizationCode(<redacted>)"
}

/** OAuth tokens for the signed-in Discord account. [expiresAtMs] is when [accessToken] stops working. */
data class DiscordTokens(val accessToken: String, val refreshToken: String, val expiresAtMs: Long) {
    override fun toString() = "DiscordTokens(<redacted>, expiresAtMs=$expiresAtMs)"
}

/** [retryable]: Discord says the same call may work later (network trouble, rate limit), so keep the sign-in. */
class DiscordBridgeException(message: String, val retryable: Boolean = false) : Exception(message)
