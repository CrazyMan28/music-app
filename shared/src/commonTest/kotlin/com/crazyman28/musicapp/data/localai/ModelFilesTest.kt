package com.crazyman28.musicapp.data.localai

import kotlin.test.Test
import kotlin.test.assertEquals
import kotlin.test.assertNotNull
import kotlin.test.assertNull
import kotlin.test.assertTrue

class ModelFilesTest {

    @Test
    fun bytesAreShownTheWayTheCatalogDescribesThem() {
        assertEquals("491 MB", formatBytes(491_400_032))
        assertEquals("1.1 GB", formatBytes(1_117_320_736))
        assertEquals("2.5 GB", formatBytes(2_491_874_688))
        assertEquals("12 KB", formatBytes(12_345))
        assertEquals("7 B", formatBytes(7))
    }

    @Test
    fun aCompleteDownloadPassesTheSizeCheck() {
        assertNull(ModelFiles.sizeProblem("Qwen", actual = 491_400_032, expected = 491_400_032))
        assertNull(ModelFiles.sizeProblem("Custom", actual = 5_000, expected = 0), "unknown size is not checked")
    }

    @Test
    fun aTruncatedOrWrongDownloadIsCaughtBeforeTheEngineTriesToLoadIt() {
        val problem = assertNotNull(ModelFiles.sizeProblem("Qwen", actual = 1_200, expected = 491_400_032))
        assertTrue("Qwen" in problem && "incomplete" in problem, problem)
    }

    @Test
    fun phoneModelFilesAreRefusedOnAComputerWithAHint() {
        assertNull(ModelFiles.fileProblem("qwen.gguf", ModelRuntime.LLAMA_CPP))
        assertNull(ModelFiles.fileProblem("Qwen.TASK", ModelRuntime.MEDIAPIPE))
        val onPc = assertNotNull(ModelFiles.fileProblem("Qwen2.5-0.5B.task", ModelRuntime.LLAMA_CPP))
        assertTrue(".gguf" in onPc && "phone" in onPc, onPc)
        val onPhone = assertNotNull(ModelFiles.fileProblem("qwen.gguf", ModelRuntime.MEDIAPIPE))
        assertTrue(".task" in onPhone, onPhone)
        assertNotNull(ModelFiles.fileProblem("notes.txt", ModelRuntime.LLAMA_CPP))
    }

    @Test
    fun fileNamesFromLinksAreMadeSafeForStorage() {
        assertEquals("my_model_.gguf", ModelFiles.sanitizeFileName("my model?.gguf"))
        assertEquals("etc_passwd.task", ModelFiles.sanitizeFileName("..etc/passwd.task"))
        assertEquals("model", ModelFiles.sanitizeFileName("..."))
    }
}
