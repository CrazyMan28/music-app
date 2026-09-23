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
    fun `format is guessed from imported file names`() {
        assertEquals(ChatFormat.GEMMA, ChatFormat.guessFromFileName("gemma3-1b-it-int4.task"))
        assertEquals(ChatFormat.PHI, ChatFormat.guessFromFileName("Phi-4-mini-instruct.task"))
        assertEquals(ChatFormat.CHATML, ChatFormat.guessFromFileName("Qwen2.5-0.5B.task"))
    }

    @Test
    fun `catalog ids and files are unique and point at task bundles`() {
        val models = LocalModelCatalog.models
        assertEquals(models.size, models.map { it.id }.toSet().size)
        assertEquals(models.size, models.map { it.fileName }.toSet().size)
        models.forEach {
            assertTrue(it.url.startsWith("https://") && it.url.endsWith("/${it.fileName}"))
            assertTrue(it.fileName.endsWith(".task"))
        }
        assertEquals(1, models.count { it.recommended })
    }
}
