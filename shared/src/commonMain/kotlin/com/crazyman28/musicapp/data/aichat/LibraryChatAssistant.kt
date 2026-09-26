package com.crazyman28.musicapp.data.aichat

import com.crazyman28.musicapp.data.db.ChatMessageEntity
import com.crazyman28.musicapp.data.mistral.ChatMessage
import com.crazyman28.musicapp.data.mistral.MistralClient
import com.crazyman28.musicapp.data.mistral.ToolCall
import com.crazyman28.musicapp.data.repository.ChatRepository
import com.crazyman28.musicapp.util.NetworkResult
import kotlinx.serialization.encodeToString
import kotlinx.serialization.json.Json
import kotlinx.serialization.json.JsonObject
import kotlinx.serialization.json.booleanOrNull
import kotlinx.serialization.json.contentOrNull
import kotlinx.serialization.json.jsonPrimitive
import kotlinx.serialization.json.longOrNull

/**
 * Multi-turn library chat: persists every turn locally, calls Mistral with tools, executes
 * library actions, and loops until the model returns a final assistant message.
 */
class LibraryChatAssistant(
    private val mistralClient: MistralClient,
    private val chatRepository: ChatRepository,
    private val toolExecutor: LibraryChatToolExecutor,
) {
    private val json = Json { ignoreUnknownKeys = true; encodeDefaults = false; isLenient = true }

    data class TurnResult(
        val assistantText: String,
        val toolNames: List<String>,
        val pendingConfirm: PendingLibraryConfirm? = null,
    )

    suspend fun sendUserMessage(sessionId: Long, userText: String): NetworkResult<TurnResult> {
        val trimmed = userText.trim()
        if (trimmed.isEmpty()) return NetworkResult.Error("Message is empty.")

        val userMessageId = chatRepository.appendMessage(sessionId, role = "user", content = trimmed)
        chatRepository.maybeAutoTitle(sessionId, trimmed)

        val history = chatRepository.listMessages(sessionId)
        val apiMessages = buildList {
            add(ChatMessage(role = "system", content = LibraryChatTools.SYSTEM_PROMPT))
            addAll(history.toApiMessages())
        }

        val usedTools = mutableListOf<String>()
        var messages = apiMessages
        var wroteAssistantOrTool = false
        var pendingConfirm: PendingLibraryConfirm? = null

        repeat(MAX_TOOL_ROUNDS) { _ ->
            when (val result = mistralClient.chat(messages, LibraryChatTools.DEFINITIONS)) {
                is NetworkResult.Error -> {
                    return if (!wroteAssistantOrTool) {
                        // First call failed: drop the user row so retry doesn't duplicate it.
                        chatRepository.deleteMessage(userMessageId)
                        result
                    } else {
                        // Mid tool-loop failure: close the turn so history stays API-valid.
                        val text = "Something went wrong talking to Mistral: ${result.message}"
                        chatRepository.appendMessage(sessionId, role = "assistant", content = text)
                        NetworkResult.Success(TurnResult(text, usedTools, pendingConfirm))
                    }
                }
                is NetworkResult.Loading -> {
                    if (!wroteAssistantOrTool) chatRepository.deleteMessage(userMessageId)
                    return NetworkResult.Error("Unexpected loading state.")
                }
                is NetworkResult.Success -> {
                    val reply = result.data
                    val toolCalls = reply.toolCalls.orEmpty()
                    if (toolCalls.isEmpty()) {
                        val text = reply.content?.trim().orEmpty().ifBlank { "Done." }
                        chatRepository.appendMessage(sessionId, role = "assistant", content = text)
                        return NetworkResult.Success(TurnResult(text, usedTools, pendingConfirm))
                    }

                    val toolCallsJson = json.encodeToString(toolCalls)
                    chatRepository.appendMessage(
                        sessionId,
                        role = "assistant",
                        content = reply.content.orEmpty(),
                        toolCallsJson = toolCallsJson,
                    )
                    wroteAssistantOrTool = true
                    messages = messages + ChatMessage(
                        role = "assistant",
                        content = reply.content,
                        toolCalls = toolCalls,
                    )

                    for (call in toolCalls) {
                        usedTools += call.function.name
                        val toolResult = toolExecutor.execute(call.function.name, call.function.arguments)
                        pendingConfirm = parsePendingConfirm(toolResult) ?: pendingConfirm
                        chatRepository.appendMessage(
                            sessionId,
                            role = "tool",
                            content = toolResult,
                            toolCallId = call.id,
                            toolName = call.function.name,
                        )
                        wroteAssistantOrTool = true
                        messages = messages + ChatMessage(
                            role = "tool",
                            content = toolResult,
                            toolCallId = call.id,
                            name = call.function.name,
                        )
                    }
                }
            }
        }
        val fallback = "I hit the tool-call limit. Tell me what to do next."
        chatRepository.appendMessage(sessionId, role = "assistant", content = fallback)
        return NetworkResult.Success(TurnResult(fallback, usedTools, pendingConfirm))
    }

    private fun parsePendingConfirm(toolResult: String): PendingLibraryConfirm? {
        val obj = runCatching { json.parseToJsonElement(toolResult) as? JsonObject }.getOrNull() ?: return null
        if (obj["needs_user_confirm"]?.jsonPrimitive?.booleanOrNull != true) return null
        val kind = obj["action"]?.jsonPrimitive?.contentOrNull ?: return null
        val id = obj["target_id"]?.jsonPrimitive?.longOrNull ?: return null
        val label = obj["label"]?.jsonPrimitive?.contentOrNull ?: return null
        return when (kind) {
            "delete_song" -> PendingLibraryConfirm.DeleteSong(id, label)
            "delete_playlist" -> PendingLibraryConfirm.DeletePlaylist(id, label)
            else -> null
        }
    }

    private fun List<ChatMessageEntity>.toApiMessages(): List<ChatMessage> = mapNotNull { msg ->
        when (msg.role) {
            "user" -> ChatMessage(role = "user", content = msg.content)
            "assistant" -> {
                val calls = msg.toolCallsJson?.let { raw ->
                    runCatching { json.decodeFromString<List<ToolCall>>(raw) }.getOrNull()
                }
                ChatMessage(role = "assistant", content = msg.content.ifBlank { null }, toolCalls = calls)
            }
            "tool" -> ChatMessage(
                role = "tool",
                content = msg.content,
                toolCallId = msg.toolCallId,
                name = msg.toolName,
            )
            else -> null
        }
    }

    companion object {
        private const val MAX_TOOL_ROUNDS = 8
    }
}

sealed interface PendingLibraryConfirm {
    val targetId: Long
    val label: String

    data class DeleteSong(override val targetId: Long, override val label: String) : PendingLibraryConfirm
    data class DeletePlaylist(override val targetId: Long, override val label: String) : PendingLibraryConfirm
}
