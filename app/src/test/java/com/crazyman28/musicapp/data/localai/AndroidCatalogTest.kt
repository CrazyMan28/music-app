package com.crazyman28.musicapp.data.localai

import org.junit.Assert.assertEquals
import org.junit.Test

class AndroidCatalogTest {

    @Test
    fun `a phone runs MediaPipe task bundles`() {
        assertEquals(ModelRuntime.MEDIAPIPE, LocalModelCatalog.runtime)
        assertEquals(LocalModelCatalog.mediaPipe, LocalModelCatalog.models)
    }
}
