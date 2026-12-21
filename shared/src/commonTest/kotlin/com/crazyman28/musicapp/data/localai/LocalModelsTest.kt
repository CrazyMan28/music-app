package com.crazyman28.musicapp.data.localai

import kotlin.test.assertEquals
import kotlin.test.assertTrue
import kotlin.test.Test

class LocalModelsTest {

    @Test
    fun `chatml wraps system and user turns and opens the assistant turn`() {
        val prompt = ChatFormat.CHATML.format("sys", "hi")
        assertEquals("<|im_start|>system\nsys<|im_end|>\n<|im_start|>user\nhi<|im_end|>\n<|im_start|>assistant\n", prompt)
    }

    @Test
    fun `gemma folds the system prompt into the user turn`() {
        val prompt = ChatFormat.GEMMA.format("sys", "hi")
        assertTrue(prompt.startsWith("<start_of_turn>user\nsys\n\nhi<end_of_turn>"))
        assertTrue(prompt.endsWith("<start_of_turn>model\n"))
    }

    @Test
    fun `each chat format names the token that ends the model's turn`() {
        assertEquals(listOf("<|im_end|>", "<|endoftext|>"), ChatFormat.CHATML.stopStrings)
        assertEquals(listOf("<|end|>", "<|endoftext|>"), ChatFormat.PHI.stopStrings)
        assertEquals(listOf("<end_of_turn>"), ChatFormat.GEMMA.stopStrings)
    }

    @Test
    fun `format is guessed from imported file names`() {
        assertEquals(ChatFormat.GEMMA, ChatFormat.guessFromFileName("gemma3-1b-it-int4.task"))
        assertEquals(ChatFormat.PHI, ChatFormat.guessFromFileName("Phi-4-mini-instruct.task"))
        assertEquals(ChatFormat.CHATML, ChatFormat.guessFromFileName("Qwen2.5-0.5B.task"))
        assertEquals(ChatFormat.PHI, ChatFormat.guessFromFileName("microsoft_Phi-4-mini-instruct-Q4_K_M.gguf"))
    }

    @Test
    fun `phone catalog ids and files are unique and point at task bundles`() {
        val models = LocalModelCatalog.mediaPipe
        assertCatalogShape(models, "task")
    }

    @Test
    fun `computer catalog holds llama cpp gguf files from hugging face`() {
        val models = LocalModelCatalog.gguf
        assertCatalogShape(models, "gguf")
        models.forEach {
            assertTrue(it.url.startsWith("https://huggingface.co/"), it.url)
            assertTrue(it.maxTokens >= 2048, "${it.id} has room for prompt + answer")
        }
        assertEquals("qwen2.5-0.5b-gguf", models.minBy { it.sizeBytes }.id, "the smallest model is the quick-start one")
    }

    @Test
    fun `the two catalogs never share an id, so a synced pick can't point at the wrong file`() {
        val phone = LocalModelCatalog.mediaPipe.map { it.id }.toSet()
        assertTrue(LocalModelCatalog.gguf.none { it.id in phone })
    }

    @Test
    fun `each runtime accepts only its own model files`() {
        assertEquals(setOf("task", "litertlm"), ModelRuntime.MEDIAPIPE.extensions)
        assertEquals(setOf("gguf"), ModelRuntime.LLAMA_CPP.extensions)
    }

    private fun assertCatalogShape(models: List<LocalModelSpec>, extension: String) {
        assertTrue(models.isNotEmpty())
        assertEquals(models.size, models.map { it.id }.toSet().size)
        assertEquals(models.size, models.map { it.fileName }.toSet().size)
        models.forEach {
            assertTrue(it.url.startsWith("https://") && it.url.endsWith("/${it.fileName}"), it.url)
            assertTrue(it.fileName.endsWith(".$extension"), it.fileName)
            assertTrue(it.sizeBytes > 100_000_000L, "${it.id} size")
        }
        assertEquals(1, models.count { it.recommended })
    }
}
