package com.crazyman28.musicapp.data.mistral

import com.crazyman28.musicapp.data.aichat.LibraryChatTools
import kotlin.test.Test
import kotlin.test.assertTrue
import kotlinx.serialization.encodeToString
import kotlinx.serialization.json.Json

/**
 * Guards the regression where encodeDefaults=false + Kotlin defaults produced
 * `"response_format":{}` and tools without `"type":"function"`, breaking cloud AI on Android.
 */
class MistralRequestEncodingTest {
    private val json = Json { ignoreUnknownKeys = true; isLenient = true; explicitNulls = false }

    @Test
    fun responseFormatIncludesJsonObjectType() {
        val request = ChatCompletionRequest(
            model = "mistral-small-latest",
            messages = listOf(ChatMessage(role = "user", content = "hi")),
            responseFormat = ResponseFormat(type = "json_object"),
        )
        val body = json.encodeToString(request)
        assertTrue(body.contains("\"response_format\""), body)
        assertTrue(body.contains("\"json_object\""), body)
        assertTrue(!body.contains("\"response_format\":{}"), body)
    }

    @Test
    fun toolsIncludeFunctionType() {
        val request = ChatCompletionRequest(
            model = "mistral-small-latest",
            messages = listOf(ChatMessage(role = "user", content = "hi")),
            tools = LibraryChatTools.DEFINITIONS.take(1),
            toolChoice = "auto",
        )
        val body = json.encodeToString(request)
        assertTrue(body.contains("\"type\":\"function\""), body)
        assertTrue(body.contains("\"list_library\""), body)
        assertTrue(!body.contains("\"tools\":null"), body)
        assertTrue(!body.contains("\"response_format\""), body)
    }
}
