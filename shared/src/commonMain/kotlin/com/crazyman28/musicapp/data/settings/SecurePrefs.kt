package com.crazyman28.musicapp.data.settings

/** The API keys the user enters at runtime (Settings screen) plus a couple of small prefs that need
 * the same "never logged, never committed" treatment. Android stores these via
 * EncryptedSharedPreferences (see AndroidSecurePrefs), desktop in an encrypted file
 * (DesktopSecurePrefs). None of it is ever synced: each device keeps its own keys. */
interface SecurePrefs {
    var mistralApiKey: String?
    var mistralModel: String
    var youtubeApiKey: String?

    /** OpenRouter (openrouter.ai) API key, for AiProvider.OPENROUTER. */
    var openRouterApiKey: String?

    /** OpenRouter model id (e.g. "meta-llama/llama-3.3-70b-instruct:free"); null until one is chosen. */
    var openRouterModel: String?

    /** Base URL of the local OpenAI-compatible server, e.g. Ollama's "http://localhost:11434/v1". */
    var localServerUrl: String

    /** Model id on the local server (e.g. "llama3.2:latest"); null until one is chosen. */
    var localServerModel: String?
    var defaultPlaylistId: Long?

    /** The sync hub this device is paired with, including its device token (JSON). Never synced. */
    var syncConnectionJson: String?

    /** How far this device has read the hub's change log (JSON). Kept here, not in the database, so a
     * restored database (Android Auto Backup restores Room but not secure prefs) is noticed. */
    var syncCursorJson: String?
}

internal const val DEFAULT_MISTRAL_MODEL = "mistral-small-latest"

/** Ollama's OpenAI-compatible endpoint, the default local server. */
internal const val DEFAULT_LOCAL_SERVER_URL = "http://localhost:11434/v1"
