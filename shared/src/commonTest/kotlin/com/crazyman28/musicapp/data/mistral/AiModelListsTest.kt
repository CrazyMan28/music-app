package com.crazyman28.musicapp.data.mistral

import kotlin.test.Test
import kotlin.test.assertEquals
import kotlin.test.assertTrue

class AiModelListsTest {

    /** Trimmed from a real `GET https://openrouter.ai/api/v1/models` answer. */
    private val openRouterModels = """
        {"data":[
          {"id":"openai/gpt-4o","pricing":{"prompt":"0.0000025","completion":"0.00001"},
           "architecture":{"output_modalities":["text"]},"supported_parameters":["tools","response_format"]},
          {"id":"google/gemma-3-27b-it:free","pricing":{"prompt":"0","completion":"0"},
           "architecture":{"output_modalities":["text"]},"supported_parameters":["max_tokens"]},
          {"id":"meta-llama/llama-3.3-70b-instruct:free","pricing":{"prompt":"0","completion":"0"},
           "architecture":{"output_modalities":["text"]},"supported_parameters":["tools","response_format"]},
          {"id":"some/zero-priced","pricing":{"prompt":"0","completion":"0","request":"0"},
           "supported_parameters":["response_format"]},
          {"id":"black-forest-labs/flux-image:free","pricing":{"prompt":"0","completion":"0"},
           "architecture":{"output_modalities":["image"]}},
          {"id":"anthropic/claude-x","pricing":{"prompt":"0.000003","completion":"0.000015"}},
          {"name":"no id"}
        ]}
    """.trimIndent()

    @Test
    fun openRouterListsFreeModelsFirstBestFitFirst() {
        val models = AiModelLists.parseOpenRouter(openRouterModels)
        assertEquals(
            listOf(
                "meta-llama/llama-3.3-70b-instruct:free", // free, tools + JSON
                "some/zero-priced", // free by price, JSON only
                "google/gemma-3-27b-it:free", // free, neither
                "anthropic/claude-x", // paid, by id
                "openai/gpt-4o",
            ),
            models.map { it.id },
        )
        assertEquals(3, models.count { it.free })
    }

    @Test
    fun openRouterSkipsModelsThatDontWriteText() {
        assertTrue(AiModelLists.parseOpenRouter(openRouterModels).none { it.id.startsWith("black-forest-labs") })
    }

    @Test
    fun openRouterToleratesGarbage() {
        assertEquals(emptyList(), AiModelLists.parseOpenRouter("<html>"))
        assertEquals(emptyList(), AiModelLists.parseOpenRouter("{\"data\":{}}"))
    }

    @Test
    fun localServerListsModelsInServerOrderWithoutEmbeddings() {
        // Ollama's GET /v1/models.
        val ollama = """
            {"object":"list","data":[
              {"id":"qwen2.5:3b","object":"model","created":1735000000,"owned_by":"library"},
              {"id":"nomic-embed-text:latest","object":"model","created":1734000000,"owned_by":"library"},
              {"id":"llama3.2:latest","object":"model","created":1733000000,"owned_by":"library"}
            ]}
        """.trimIndent()
        assertEquals(listOf("qwen2.5:3b", "llama3.2:latest"), AiModelLists.parseLocalServer(ollama))
        assertEquals(emptyList(), AiModelLists.parseLocalServer("{\"object\":\"list\",\"data\":[]}"))
    }

    @Test
    fun mistralKeepsChatModelsOnly() {
        val body = """
            {"data":[
              {"id":"mistral-small-latest","capabilities":{"completion_chat":true}},
              {"id":"mistral-embed","capabilities":{"completion_chat":false}},
              {"id":"codestral-latest"},
              {"id":"mistral-ocr-latest","capabilities":{"completion_chat":true}}
            ]}
        """.trimIndent()
        assertEquals(listOf("codestral-latest", "mistral-small-latest"), AiModelLists.parseMistral(body))
    }
}
