package com.crazyman28.musicapp.data.ai

import com.crazyman28.musicapp.data.localai.InstalledModel
import kotlinx.coroutines.flow.MutableStateFlow
import kotlinx.coroutines.flow.StateFlow

/** On-device AI is out of scope for Windows v1 (see the project plan) - always reports no active
 * model, so SongAi's readiness() always resolves to MissingModel and the UI hides the picker via
 * onDeviceAiSupported() = false. */
class DesktopOnDeviceAiEngine : OnDeviceAiEngine {
    override val activeModel: StateFlow<InstalledModel?> = MutableStateFlow(null)
    override suspend fun generate(model: InstalledModel, system: String, user: String): String =
        throw UnsupportedOperationException("On-device AI isn't available on Windows yet.")
}
