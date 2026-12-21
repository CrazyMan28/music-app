package com.crazyman28.musicapp.data.mistral

import kotlinx.serialization.json.Json
import kotlinx.serialization.json.JsonArray
import kotlinx.serialization.json.JsonElement
import kotlinx.serialization.json.JsonObject
import kotlinx.serialization.json.JsonPrimitive
import kotlinx.serialization.json.contentOrNull
import kotlinx.serialization.json.doubleOrNull

/** Parses the `GET /models` answers of each provider into the ids Settings offers in its model picker. */
object AiModelLists {
    private val json = Json { ignoreUnknownKeys = true; isLenient = true }

    /** Mistral: chat-capable models only (no embeddings, moderation or OCR), sorted. */
    fun parseMistral(body: String): List<String> = entries(body).mapNotNull { obj ->
        val id = obj.string("id") ?: return@mapNotNull null
        val chat = (obj["capabilities"] as? JsonObject)?.string("completion_chat")
        id.takeIf { chat == null || chat == "true" }
    }.filterNot { it.contains("embed") || it.contains("moderation") || it.contains("ocr") }.distinct().sorted()

    /**
     * OpenRouter: text-output models with the free ones first. Free models are ranked by what the app
     * uses (tool calling for library chat, then JSON mode), keeping OpenRouter's own order otherwise
     * (newest first); paid models follow, sorted by id.
     */
    fun parseOpenRouter(body: String): List<OpenRouterModel> {
        val models = entries(body).mapNotNull { obj ->
            val id = obj.string("id") ?: return@mapNotNull null
            val outputs = ((obj["architecture"] as? JsonObject)?.get("output_modalities") as? JsonArray)
                ?.mapNotNull { (it as? JsonPrimitive)?.contentOrNull }
            if (outputs != null && "text" !in outputs) return@mapNotNull null
            val params = (obj["supported_parameters"] as? JsonArray)
                ?.mapNotNull { (it as? JsonPrimitive)?.contentOrNull }
                .orEmpty()
            OpenRouterModel(
                id = id,
                free = isFree(id, obj["pricing"] as? JsonObject),
                supportsTools = "tools" in params,
                supportsJson = "response_format" in params || "structured_outputs" in params,
            )
        }.distinctBy { it.id }
        val free = models.filter { it.free }
            .sortedWith(compareByDescending<OpenRouterModel> { it.supportsTools }.thenByDescending { it.supportsJson })
        val paid = models.filterNot { it.free }.sortedBy { it.id }
        return free + paid
    }

    /**
     * Ollama / LM Studio (OpenAI format, `{"data":[{"id":...}]}`): every model except embedding
     * models, in the server's order (Ollama lists the most recently pulled first).
     */
    fun parseLocalServer(body: String): List<String> = entries(body)
        .mapNotNull { it.string("id") }
        .filterNot { it.contains("embed", ignoreCase = true) }
        .distinct()

    /** A ":free" variant, or one whose prompt and completion prices are both zero. */
    private fun isFree(id: String, pricing: JsonObject?): Boolean {
        if (id.endsWith(":free")) return true
        pricing ?: return false
        val prompt = pricing.price("prompt") ?: return false
        val completion = pricing.price("completion") ?: return false
        return prompt == 0.0 && completion == 0.0
    }

    private fun JsonObject.price(key: String): Double? =
        (this[key] as? JsonPrimitive)?.let { it.doubleOrNull ?: it.contentOrNull?.toDoubleOrNull() }

    private fun entries(body: String): List<JsonObject> {
        val root: JsonElement = runCatching { json.parseToJsonElement(body) }.getOrNull() ?: return emptyList()
        val data = (root as? JsonObject)?.get("data") as? JsonArray ?: return emptyList()
        return data.mapNotNull { it as? JsonObject }
    }

    private fun JsonObject.string(key: String): String? = (this[key] as? JsonPrimitive)?.contentOrNull
}

data class OpenRouterModel(
    val id: String,
    val free: Boolean,
    val supportsTools: Boolean,
    val supportsJson: Boolean,
)
