package com.crazyman28.musicapp.data.mistral

import kotlinx.serialization.SerialName
import kotlinx.serialization.Serializable
import kotlinx.serialization.json.JsonElement
import kotlinx.serialization.json.JsonObject

@Serializable
data class ChatMessage(
    val role: String,
    val content: String? = null,
    @SerialName("tool_calls") val toolCalls: List<ToolCall>? = null,
    @SerialName("tool_call_id") val toolCallId: String? = null,
    val name: String? = null,
)

@Serializable
data class ToolCall(
    val id: String,
    /** Required by the API — do not give this a Kotlin default or encodeDefaults=false will omit it. */
    val type: String,
    val function: ToolFunctionCall,
)

@Serializable
data class ToolFunctionCall(
    val name: String,
    val arguments: String,
)

@Serializable
data class ChatTool(
    /** Required by the API — do not give this a Kotlin default or encodeDefaults=false will omit it. */
    val type: String,
    val function: ChatToolFunction,
)

@Serializable
data class ChatToolFunction(
    val name: String,
    val description: String,
    val parameters: JsonObject,
)

/**
 * Mistral JSON-mode wrapper. [type] has no Kotlin default on purpose: with Ktor's
 * `encodeDefaults = false`, a defaulted property would serialize as `{}` and break cloud AI.
 */
@Serializable
data class ResponseFormat(
    val type: String,
)

@Serializable
data class ChatCompletionRequest(
    val model: String,
    val messages: List<ChatMessage>,
    val temperature: Double = 0.3,
    @SerialName("response_format") val responseFormat: ResponseFormat? = null,
    val tools: List<ChatTool>? = null,
    @SerialName("tool_choice") val toolChoice: String? = null,
)

@Serializable
data class ChatCompletionResponse(
    val choices: List<Choice> = emptyList(),
) {
    @Serializable
    data class Choice(
        val message: ChatMessage? = null,
        @SerialName("finish_reason") val finishReason: String? = null,
    )
}

@Serializable
data class MistralErrorBody(
    val message: String? = null,
)

/** Helper to build a JSON Schema object for tool parameters. */
fun toolParams(vararg properties: Pair<String, JsonObject>, required: List<String> = emptyList()): JsonObject {
    val props = JsonObject(properties.toMap())
    val map = linkedMapOf<String, JsonElement>(
        "type" to kotlinx.serialization.json.JsonPrimitive("object"),
        "properties" to props,
    )
    if (required.isNotEmpty()) {
        map["required"] = kotlinx.serialization.json.JsonArray(
            required.map { kotlinx.serialization.json.JsonPrimitive(it) },
        )
    }
    return JsonObject(map)
}

fun stringProp(description: String): JsonObject = JsonObject(
    mapOf(
        "type" to kotlinx.serialization.json.JsonPrimitive("string"),
        "description" to kotlinx.serialization.json.JsonPrimitive(description),
    ),
)

fun integerProp(description: String): JsonObject = JsonObject(
    mapOf(
        "type" to kotlinx.serialization.json.JsonPrimitive("integer"),
        "description" to kotlinx.serialization.json.JsonPrimitive(description),
    ),
)

fun booleanProp(description: String): JsonObject = JsonObject(
    mapOf(
        "type" to kotlinx.serialization.json.JsonPrimitive("boolean"),
        "description" to kotlinx.serialization.json.JsonPrimitive(description),
    ),
)

fun functionTool(name: String, description: String, parameters: JsonObject): ChatTool =
    ChatTool(type = "function", function = ChatToolFunction(name = name, description = description, parameters = parameters))
