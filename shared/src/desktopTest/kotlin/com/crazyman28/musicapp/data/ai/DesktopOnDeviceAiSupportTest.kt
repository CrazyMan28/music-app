package com.crazyman28.musicapp.data.ai

import kotlin.test.Test
import kotlin.test.assertTrue

class DesktopOnDeviceAiSupportTest {

    @Test
    fun onDeviceAiIsOfferedOnAComputer() {
        assertTrue(onDeviceAiSupported(), "Windows and Linux run GGUF models with the built-in llama.cpp engine")
    }
}
