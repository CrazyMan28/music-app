package com.crazyman28.musicapp.data.ai

import com.crazyman28.musicapp.data.localai.InstalledModel
import kotlinx.coroutines.flow.StateFlow

/**
 * The on-device model backend SongAi routes to for AiEngine.ON_DEVICE. Android runs `.task` bundles
 * through MediaPipe LLM Inference; Windows and Linux run GGUF files through llama.cpp. Failures are
 * thrown as LocalLlmException with a message meant for the user.
 */
interface OnDeviceAiEngine {
    val activeModel: StateFlow<InstalledModel?>
    suspend fun generate(model: InstalledModel, system: String, user: String): String

    /** Frees the loaded model now (it is about to be deleted, or another one was picked). */
    fun unload() {}

    /**
     * Frees the model in [filePath] if it is loaded, returning once it is freed - call before
     * deleting that file. Windows can't delete a file llama.cpp still has memory-mapped, and the
     * engine may still hold a model that is no longer the active one. The default just unloads.
     */
    suspend fun release(filePath: String) = unload()
}
