package com.crazyman28.musicapp.data.aichat

import com.crazyman28.musicapp.data.db.ChatMessageEntity
import com.crazyman28.musicapp.data.mistral.ChatMessage
import com.crazyman28.musicapp.data.mistral.MistralClient
import com.crazyman28.musicapp.data.mistral.ToolCall
import com.crazyman28.musicapp.data.repository.ChatRepository
import com.crazyman28.musicapp.util.NetworkResult
import kotlinx.serialization.encodeToString
import kotlinx.serialization.json.Json

/**
 * Multi-turn library chat: persists every turn locally, calls Mistral with tools, executes
 * library actions, and loops until the model returns a final assistant message.
 */
class LibraryChatAssistant(
    private val mistralClient: MistralClient,
    private val chatRepository: ChatRepository,
    private val toolExecutor: LibraryChatToolExecutor,
) {
    private val json = Json { ignoreUnknownKeys = true; encodeDefaults = false }

    data class TurnResult(
        val assistantText: String,
        val toolNames: List<String>,
    )

    suspend fun sendUserMessage(sessionId: Long, userText: String): NetworkResult<TurnResult> {
        val trimmed = userText.trim()
        if (trimmed.isEmpty()) return NetworkResult.Error("Message is empty.")

        chatRepository.appendMessage(sessionId, role = "user", content = trimmed)
        chatRepository.maybeAutoTitle(sessionId, trimmed)

        val history = chatRepository.listMessages(sessionId)
        val apiMessages = buildList {
            add(ChatMessage(role = "system", content = LibraryChatTools.SYSTEM_PROMPT))
            addAll(history.toApiMessages())
        }

        val usedTools = mutableListOf<String>()
        var messages = apiMessages
        repeat(MAX_TOOL_ROUNDS) { _ ->
            when (val result = mistralClient.chat(messages, LibraryChatTools.DEFINITIONS)) {
                is NetworkResult.Error -> return result
                is NetworkResult.Loading -> return NetworkResult.Error("Unexpected loading state.")
                is NetworkResult.Success -> {
                    val reply = result.data
                    val toolCalls = reply.toolCalls.orEmpty()
                    if (toolCalls.isEmpty()) {
                        val text = reply.content?.trim().orEmpty().ifBlank { "Done." }
                        chatRepository.appendMessage(sessionId, role = "assistant", content = text)
                        return NetworkResult.Success(TurnResult(text, usedTools))
                    }

                    val toolCallsJson = json.encodeToString(toolCalls)
                    chatRepository.appendMessage(
                        sessionId,
                        role = "assistant",
                        content = reply.content.orEmpty(),
                        toolCallsJson = toolCallsJson,
                    )
                    messages = messages + ChatMessage(
                        role = "assistant",
                        content = reply.content,
                        toolCalls = toolCalls,
                    )

                    for (call in toolCalls) {
                        usedTools += call.function.name
                        val toolResult = toolExecutor.execute(call.function.name, call.function.arguments)
                        chatRepository.appendMessage(
                            sessionId,
                            role = "tool",
                            content = toolResult,
                            toolCallId = call.id,
                            toolName = call.function.name,
                        )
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
        return NetworkResult.Success(TurnResult(fallback, usedTools))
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
