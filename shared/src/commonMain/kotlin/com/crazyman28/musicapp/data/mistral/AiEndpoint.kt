package com.crazyman28.musicapp.data.mistral

import com.crazyman28.musicapp.data.settings.AiProvider
import com.crazyman28.musicapp.data.settings.SecurePrefs

/**
 * Where a chat-completions request goes and how it is signed, for one [AiProvider]. Every provider
 * speaks the OpenAI-style API, so only these values differ between them.
 */
data class AiEndpoint(
    val provider: AiProvider,
    /** Base URL without a trailing slash, ending at the API version (".../v1"). */
    val baseUrl: String,
    val apiKey: String?,
    /** Model id to send; blank only for an endpoint built to test a connection. */
    val model: String,
    val extraHeaders: Map<String, String> = emptyMap(),
) {
    fun url(path: String): String = "$baseUrl/${path.trimStart('/')}"

    /** Every header the request needs: the bearer key (when there is one) plus [extraHeaders]. */
    fun headers(): Map<String, String> = buildMap {
        apiKey?.let { put("Authorization", "Bearer $it") }
        putAll(extraHeaders)
    }

    override fun toString(): String =
        "AiEndpoint(provider=$provider, baseUrl=$baseUrl, apiKey=${if (apiKey == null) "none" else "***"}, model=$model)"
}

object AiEndpoints {
    const val MISTRAL_BASE_URL = "https://api.mistral.ai/v1"
    const val OPENROUTER_BASE_URL = "https://openrouter.ai/api/v1"
    const val OLLAMA_URL = "http://localhost:11434/v1"
    const val LM_STUDIO_URL = "http://localhost:1234/v1"

    /** OpenRouter's app attribution headers (https://openrouter.ai/docs/api-reference/overview). */
    val OPENROUTER_HEADERS: Map<String, String> = mapOf(
        "HTTP-Referer" to "https://github.com/CrazyMan28/music-app",
        "X-Title" to "MusicApp",
    )

    /**
     * The endpoint for [provider] from saved settings, or null when it isn't set up yet: no API key
     * (Mistral, OpenRouter), or no model chosen (OpenRouter, local server). Mistral always has a
     * model because it falls back to mistral-small-latest.
     */
    fun resolve(provider: AiProvider, prefs: SecurePrefs): AiEndpoint? = when (provider) {
        AiProvider.MISTRAL -> prefs.mistralApiKey?.let { key ->
            AiEndpoint(provider, MISTRAL_BASE_URL, key, prefs.mistralModel)
        }
        AiProvider.OPENROUTER -> {
            val key = prefs.openRouterApiKey
            val model = prefs.openRouterModel
            if (key == null || model.isNullOrBlank()) null else AiEndpoint(provider, OPENROUTER_BASE_URL, key, model, OPENROUTER_HEADERS)
        }
        AiProvider.LOCAL_SERVER -> prefs.localServerModel?.takeIf { it.isNotBlank() }?.let { model ->
            AiEndpoint(provider, normalizeBaseUrl(prefs.localServerUrl), null, model)
        }
    }

    /**
     * An endpoint for testing a value the user typed but may not have saved: an API key for
     * Mistral/OpenRouter, a server URL for the local server.
     */
    fun forConnectionTest(provider: AiProvider, keyOrUrl: String): AiEndpoint = when (provider) {
        AiProvider.MISTRAL -> AiEndpoint(provider, MISTRAL_BASE_URL, keyOrUrl.trim(), model = "")
        AiProvider.OPENROUTER -> AiEndpoint(provider, OPENROUTER_BASE_URL, keyOrUrl.trim(), model = "", extraHeaders = OPENROUTER_HEADERS)
        AiProvider.LOCAL_SERVER -> AiEndpoint(provider, normalizeBaseUrl(keyOrUrl), apiKey = null, model = "")
    }

    /**
     * Turns what a user might type ("localhost:11434", "http://127.0.0.1:1234/", "http://pc:11434/v1")
     * into a base URL: adds http:// when there's no scheme, drops trailing slashes, and adds /v1 when
     * no path was given (Ollama and LM Studio both serve the OpenAI API there).
     */
    fun normalizeBaseUrl(raw: String): String {
        var url = raw.trim().trimEnd('/')
        if (url.isEmpty()) return OLLAMA_URL
        if (!url.contains("://")) url = "http://$url"
        val afterScheme = url.substringAfter("://")
        if (!afterScheme.contains('/')) url = "$url/v1"
        return url
    }

    /** Which well-known local server [baseUrl] points at, judged by its port. */
    fun localServerKind(baseUrl: String): LocalServerKind {
        val hostPort = baseUrl.substringAfter("://").substringBefore('/')
        return when (hostPort.substringAfterLast(':', "")) {
            "11434" -> LocalServerKind.OLLAMA
            "1234" -> LocalServerKind.LM_STUDIO
            else -> LocalServerKind.OTHER
        }
    }
}

enum class LocalServerKind(val label: String) {
    OLLAMA("Ollama"),
    LM_STUDIO("LM Studio"),
    OTHER("the local AI server"),
}
