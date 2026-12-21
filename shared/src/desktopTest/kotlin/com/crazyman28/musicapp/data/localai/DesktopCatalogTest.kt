package com.crazyman28.musicapp.data.localai

import kotlin.test.Test
import kotlin.test.assertEquals

class DesktopCatalogTest {

    @Test
    fun aComputerRunsGgufModelsWithLlamaCpp() {
        assertEquals(ModelRuntime.LLAMA_CPP, LocalModelCatalog.runtime)
        assertEquals(LocalModelCatalog.gguf, LocalModelCatalog.models)
    }
}
