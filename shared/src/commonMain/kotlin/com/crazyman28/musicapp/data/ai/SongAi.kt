package com.crazyman28.musicapp.data.ai

import com.crazyman28.musicapp.data.localai.InstalledModel
import com.crazyman28.musicapp.data.localai.LocalLlmException
import com.crazyman28.musicapp.data.mistral.AiEndpoints
import com.crazyman28.musicapp.data.mistral.DISCOVERY_SYSTEM_PROMPT
import com.crazyman28.musicapp.data.mistral.MistralClient
import com.crazyman28.musicapp.data.mistral.MistralQueryParser
import com.crazyman28.musicapp.data.mistral.MistralRecommendationParser
import com.crazyman28.musicapp.data.mistral.SONG_QUERY_SYSTEM_PROMPT
import com.crazyman28.musicapp.data.model.AiRecommendations
import com.crazyman28.musicapp.data.model.SongQuery
import com.crazyman28.musicapp.data.settings.AiEngine
import com.crazyman28.musicapp.data.settings.AiProvider
import com.crazyman28.musicapp.data.settings.AppPreferences
import com.crazyman28.musicapp.data.settings.SecurePrefs
import com.crazyman28.musicapp.util.NetworkResult
import kotlin.coroutines.cancellation.CancellationException
import kotlinx.coroutines.flow.Flow
import kotlinx.coroutines.flow.combine

/** Whether the AI tab can answer right now, and if not, what the user needs to set up. */
sealed interface AiReadiness {
    /** [provider] is set for [AiEngine.CLOUD]; [modelName] for [AiEngine.ON_DEVICE]. */
    data class Ready(val engine: AiEngine, val modelName: String?, val provider: AiProvider? = null) : AiReadiness

    /** The cloud engine's provider isn't set up yet (no key, or no model/server for OpenRouter and local). */
    data class MissingKey(val provider: AiProvider) : AiReadiness
    data object MissingModel : AiReadiness
}

/**
 * Single entry point for the AI features. Routes to the selected AI provider (Mistral, OpenRouter or
 * a local server, see [AiProvider]) or to a model running on the phone, depending on Settings >
 * AI engine. All speak the same JSON, parsed by the same code.
 */
class SongAi(
    private val mistralClient: MistralClient,
    private val securePrefs: SecurePrefs,
    private val appPreferences: AppPreferences,
    private val onDeviceAi: OnDeviceAiEngine,
) {
    fun readiness(): AiReadiness = when (appPreferences.aiEngine.value) {
        AiEngine.CLOUD -> cloudReadiness(appPreferences.aiProvider.value, securePrefs)
        AiEngine.ON_DEVICE -> onDeviceAi.activeModel.value
            ?.let { AiReadiness.Ready(AiEngine.ON_DEVICE, it.name) }
            ?: AiReadiness.MissingModel
    }

    /** Re-evaluates [readiness] whenever the engine, provider or active model changes (keys aren't observable). */
    fun readinessUpdates(): Flow<AiReadiness> =
        combine(appPreferences.aiEngine, appPreferences.aiProvider, onDeviceAi.activeModel) { _, _, _ -> readiness() }

    suspend fun resolveSongQuery(userText: String): NetworkResult<SongQuery> = when (appPreferences.aiEngine.value) {
        AiEngine.CLOUD -> mistralClient.resolveSongQuery(userText)
        AiEngine.ON_DEVICE -> runLocal(SONG_QUERY_SYSTEM_PROMPT.trim(), userText) { MistralQueryParser.parse(it) }
    }

    suspend fun recommendSongs(userText: String): NetworkResult<AiRecommendations> = when (appPreferences.aiEngine.value) {
        AiEngine.CLOUD -> mistralClient.recommendSongs(userText)
        AiEngine.ON_DEVICE -> runLocal(LOCAL_DISCOVERY_PROMPT, userText) { MistralRecommendationParser.parse(it) }
    }

    private suspend fun <T> runLocal(system: String, user: String, parse: (String) -> T?): NetworkResult<T> {
        val model: InstalledModel = onDeviceAi.activeModel.value
            ?: return NetworkResult.Error("Download an on-device model first (Settings › On-device models).")
        val raw = try {
            onDeviceAi.generate(model, system, user)
        } catch (e: CancellationException) {
            throw e
        } catch (e: LocalLlmException) {
            return NetworkResult.Error(e.message ?: "On-device model failed.", e)
        } catch (t: Throwable) {
            // Engines are meant to throw LocalLlmException, but a native library that won't load
            // or an unexpected runtime error must still reach the screen as words, not a crash.
            return NetworkResult.Error("${model.name} couldn't run: ${t.message ?: t::class.simpleName}", t)
        }
        if (raw.isBlank()) return NetworkResult.Error("${model.name} returned no answer. Try again, or try a bigger model.")
        return parse(raw)?.let { NetworkResult.Success(it) }
            ?: NetworkResult.Error("${model.name} gave an answer the app couldn't read. Try again or rephrase - bigger models are more reliable.")
    }

    companion object {
        /** Whether [provider] has everything a request needs, from saved settings alone. */
        fun cloudReadiness(provider: AiProvider, securePrefs: SecurePrefs): AiReadiness =
            if (AiEndpoints.resolve(provider, securePrefs) == null) {
                AiReadiness.MissingKey(provider)
            } else {
                AiReadiness.Ready(AiEngine.CLOUD, null, provider)
            }

        /**
         * Small models have a short context window (prompt + answer ~ 1280 tokens) and write
         * slowly, so ask for fewer songs than the cloud model does.
         */
        val LOCAL_DISCOVERY_PROMPT: String = DISCOVERY_SYSTEM_PROMPT.trim()
            .replace("an array of 8 objects", "an array of $LOCAL_SONG_COUNT objects")

        const val LOCAL_SONG_COUNT = 6
    }
}
