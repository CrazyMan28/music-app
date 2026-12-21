package com.crazyman28.musicapp.data.ai

import com.crazyman28.musicapp.data.localai.InstalledModel
import com.crazyman28.musicapp.data.localai.LocalLlm
import com.crazyman28.musicapp.data.localai.LocalModelRepository
import kotlinx.coroutines.flow.StateFlow

class AndroidOnDeviceAiEngine(
    private val localModels: LocalModelRepository,
    private val localLlm: LocalLlm,
) : OnDeviceAiEngine {
    override val activeModel: StateFlow<InstalledModel?> get() = localModels.activeModel
    override suspend fun generate(model: InstalledModel, system: String, user: String): String =
        localLlm.generate(model, system, user)

    override fun unload() = localLlm.unload()
}
