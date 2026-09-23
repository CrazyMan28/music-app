package com.crazyman28.musicapp.data.ai

import com.crazyman28.musicapp.data.localai.InstalledModel
import kotlinx.coroutines.flow.StateFlow

/** The on-device model backend SongAi routes to for AiEngine.ON_DEVICE. Android's actual runs it
 * through MediaPipe LLM Inference; desktop (out of scope for v1, see the project plan) reports
 * unsupported - the engine picker/Models page simply don't render there. */
interface OnDeviceAiEngine {
    val activeModel: StateFlow<InstalledModel?>
    suspend fun generate(model: InstalledModel, system: String, user: String): String
}
