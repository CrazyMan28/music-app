package com.crazyman28.musicapp.data.ai

/**
 * Whether Settings offers a local OpenAI-compatible server (Ollama, LM Studio) as the AI provider.
 * Desktop only: a phone has no such server, and Android runs local models in-process instead
 * (see [onDeviceAiSupported]).
 */
expect fun localAiServerSupported(): Boolean
