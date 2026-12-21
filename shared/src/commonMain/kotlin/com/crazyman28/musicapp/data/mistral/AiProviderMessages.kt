package com.crazyman28.musicapp.data.mistral

import com.crazyman28.musicapp.data.ai.thisDeviceNoun
import com.crazyman28.musicapp.data.settings.AiProvider

/** Friendly, provider-specific error copy shared by the chat client, Settings and the AI screens. */
object AiProviderMessages {

    /** What to do when [provider] is selected but not set up yet. */
    fun notConfigured(provider: AiProvider): String = when (provider) {
        AiProvider.MISTRAL -> "Set your Mistral API key in Settings first."
        AiProvider.OPENROUTER -> "Add your OpenRouter key in Settings and test it - that also picks a free model."
        AiProvider.LOCAL_SERVER -> "Connect your local model in Settings: start Ollama or LM Studio, then press Test connection."
    }

    /** Banner copy for an AI screen when [provider] isn't set up; [offerOnDevice] adds the phone-model route. */
    fun setupHint(provider: AiProvider, offerOnDevice: Boolean): String {
        val first = when (provider) {
            AiProvider.MISTRAL -> "Add your Mistral API key in Settings"
            AiProvider.OPENROUTER -> "Add your OpenRouter key in Settings (it has free models)"
            AiProvider.LOCAL_SERVER -> "Start Ollama or LM Studio on this computer and connect it in Settings"
        }
        return if (offerOnDevice) "$first, or download a model to run AI offline on this $thisDeviceNoun." else "$first."
    }

    /** [endpoint] answered with a non-2xx status. [body] is the response text, used for a few known cases. */
    fun httpError(endpoint: AiEndpoint, code: Int, body: String = ""): String {
        val name = endpoint.provider.shortName
        return when (endpoint.provider) {
            AiProvider.MISTRAL -> when (code) {
                401, 403 -> "Mistral rejected the API key (HTTP $code). Check it in Settings, or make a new one at console.mistral.ai/api-keys."
                402 -> "Mistral needs credit for API use (HTTP 402). Add credit in console.mistral.ai under Billing, or switch to OpenRouter's free models."
                429 -> "Mistral rate limit reached - wait a moment and try again."
                in 500..599 -> "Mistral is having trouble right now (HTTP $code)."
                else -> "Mistral request failed (HTTP $code)${body.shortDetail()}."
            }
            AiProvider.OPENROUTER -> when (code) {
                401, 403 -> "OpenRouter rejected the API key (HTTP $code). Check it in Settings, or create a new one at openrouter.ai/keys."
                402 -> "Your OpenRouter account is out of credits. Pick a model ending in \":free\" in Settings."
                404 -> "OpenRouter doesn't have the model \"${endpoint.model}\" any more. Test your key in Settings and pick another one."
                429 -> "OpenRouter's limit for this model is reached (free models have a daily cap). Wait a bit or pick another free model in Settings."
                in 500..599 -> "OpenRouter or the model's host is having trouble right now (HTTP $code). Try again or pick another model."
                else -> "OpenRouter request failed (HTTP $code)${body.shortDetail()}."
            }
            AiProvider.LOCAL_SERVER -> {
                val server = AiEndpoints.localServerKind(endpoint.baseUrl)
                when {
                    code == 404 && body.contains("model", ignoreCase = true) && server == LocalServerKind.OLLAMA ->
                        "Ollama doesn't have \"${endpoint.model}\". Run `ollama pull ${endpoint.model}` or pick another model in Settings."
                    code == 404 && body.contains("model", ignoreCase = true) ->
                        "${server.label.replaceFirstChar { it.uppercase() }} doesn't have \"${endpoint.model}\" loaded. Load it or pick another model in Settings."
                    code == 404 -> "${endpoint.baseUrl} isn't an OpenAI-compatible address. For Ollama use ${AiEndpoints.OLLAMA_URL}, for LM Studio ${AiEndpoints.LM_STUDIO_URL}."
                    code == 429 -> "$name is busy - wait a moment and try again."
                    else -> "${server.label.replaceFirstChar { it.uppercase() }} couldn't answer (HTTP $code)${body.shortDetail()}."
                }
            }
        }
    }

    /** The request never got an answer (connection refused, DNS, timeout...). */
    fun networkError(endpoint: AiEndpoint, cause: Throwable): String = when (endpoint.provider) {
        AiProvider.LOCAL_SERVER -> when (AiEndpoints.localServerKind(endpoint.baseUrl)) {
            LocalServerKind.OLLAMA -> "Ollama isn't running - start it, or install it from ollama.com/download."
            LocalServerKind.LM_STUDIO -> "LM Studio's server isn't running - open LM Studio, go to the Developer tab and start the server."
            LocalServerKind.OTHER -> "Can't reach the local AI server at ${endpoint.baseUrl} - check that it's running."
        }
        else -> "Couldn't reach ${endpoint.provider.shortName}: ${cause.message ?: cause::class.simpleName}. Check your internet connection."
    }

    /** The server answered 2xx but without a usable message. */
    fun noContent(provider: AiProvider): String = "${provider.shortName} returned no answer. Try again."

    /** The answer wasn't the JSON the app asked for. */
    fun unreadable(provider: AiProvider): String = when (provider) {
        AiProvider.LOCAL_SERVER -> "The local model gave an answer the app couldn't read. Try again or rephrase - bigger models are more reliable."
        else -> "Couldn't understand ${provider.shortName}'s response. Try rephrasing."
    }

    private fun String.shortDetail(): String {
        val text = trim().replace(Regex("\\s+"), " ")
        return if (text.isEmpty()) "" else ": ${text.take(160)}"
    }
}
