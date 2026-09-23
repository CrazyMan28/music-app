package com.crazyman28.musicapp.data.ai

import com.crazyman28.musicapp.data.localai.InstalledModel
import com.crazyman28.musicapp.data.localai.LocalLlm
import com.crazyman28.musicapp.data.localai.LocalLlmException
import com.crazyman28.musicapp.data.localai.LocalModelRepository
import com.crazyman28.musicapp.data.mistral.DISCOVERY_SYSTEM_PROMPT
import com.crazyman28.musicapp.data.mistral.MistralClient
import com.crazyman28.musicapp.data.mistral.MistralQueryParser
import com.crazyman28.musicapp.data.mistral.MistralRecommendationParser
import com.crazyman28.musicapp.data.mistral.SONG_QUERY_SYSTEM_PROMPT
import com.crazyman28.musicapp.data.model.AiRecommendations
import com.crazyman28.musicapp.data.model.SongQuery
import com.crazyman28.musicapp.data.settings.AiEngine
import com.crazyman28.musicapp.data.settings.AppPreferences
import com.crazyman28.musicapp.data.settings.SecurePrefs
import com.crazyman28.musicapp.util.NetworkResult
import javax.inject.Inject
import kotlinx.coroutines.flow.Flow
import kotlinx.coroutines.flow.combine
import javax.inject.Singleton

/** Whether the AI tab can answer right now, and if not, what the user needs to set up. */
sealed interface AiReadiness {
    data class Ready(val engine: AiEngine, val modelName: String?) : AiReadiness
    data object MissingKey : AiReadiness
    data object MissingModel : AiReadiness
}

/**
 * Single entry point for the AI features. Routes to Mistral in the cloud or to a model running on
 * the phone, depending on Settings > AI engine. Both speak the same JSON, parsed by the same code.
 */
@Singleton
class SongAi @Inject constructor(
    private val mistralClient: MistralClient,
    private val securePrefs: SecurePrefs,
    private val appPreferences: AppPreferences,
    private val localModels: LocalModelRepository,
    private val localLlm: LocalLlm,
) {
    fun readiness(): AiReadiness = when (appPreferences.aiEngine.value) {
        AiEngine.CLOUD -> if (securePrefs.mistralApiKey == null) AiReadiness.MissingKey else AiReadiness.Ready(AiEngine.CLOUD, null)
        AiEngine.ON_DEVICE -> localModels.activeModel.value
            ?.let { AiReadiness.Ready(AiEngine.ON_DEVICE, it.name) }
            ?: AiReadiness.MissingModel
    }

    /** Re-evaluates [readiness] whenever the engine or active model changes (the API key isn't observable). */
    fun readinessUpdates(): Flow<AiReadiness> =
        combine(appPreferences.aiEngine, localModels.activeModel) { _, _ -> readiness() }

    suspend fun resolveSongQuery(userText: String): NetworkResult<SongQuery> = when (appPreferences.aiEngine.value) {
        AiEngine.CLOUD -> mistralClient.resolveSongQuery(userText)
        AiEngine.ON_DEVICE -> runLocal(SONG_QUERY_SYSTEM_PROMPT.trim(), userText) { MistralQueryParser.parse(it) }
    }

    suspend fun recommendSongs(userText: String): NetworkResult<AiRecommendations> = when (appPreferences.aiEngine.value) {
        AiEngine.CLOUD -> mistralClient.recommendSongs(userText)
        AiEngine.ON_DEVICE -> runLocal(LOCAL_DISCOVERY_PROMPT, userText) { MistralRecommendationParser.parse(it) }
    }

    private suspend fun <T> runLocal(system: String, user: String, parse: (String) -> T?): NetworkResult<T> {
        val model: InstalledModel = localModels.activeModel.value
            ?: return NetworkResult.Error("Download an on-device model first (Settings › On-device models).")
        return try {
            val raw = localLlm.generate(model, system, user)
            parse(raw)?.let { NetworkResult.Success(it) }
                ?: NetworkResult.Error("${model.name} gave an answer the app couldn't read. Try again or rephrase - bigger models are more reliable.")
        } catch (e: LocalLlmException) {
            NetworkResult.Error(e.message ?: "On-device model failed.")
        }
    }

    internal companion object {
        /**
         * Small models have a short context window (prompt + answer ≈ 1280 tokens) and write
         * slowly, so ask for fewer songs than the cloud model does.
         */
        val LOCAL_DISCOVERY_PROMPT: String = DISCOVERY_SYSTEM_PROMPT.trim()
            .replace("an array of 8 objects", "an array of $LOCAL_SONG_COUNT objects")

        const val LOCAL_SONG_COUNT = 6
    }
}
