package com.crazyman28.musicapp.data.settings

import com.crazyman28.musicapp.data.ai.localAiServerSupported

/**
 * Which service answers when the AI engine is [AiEngine.CLOUD]. All three speak the OpenAI-style
 * chat-completions API, so one client serves them (see MistralClientImpl). Stored per device in
 * [AppPreferences] and never synced: the keys and the local server belong to this device.
 */
enum class AiProvider(
    /** Full name for pickers and headings. */
    val label: String,
    /** Short name for inline copy ("Ask Mistral", "OpenRouter rejected the key"). */
    val shortName: String,
) {
    MISTRAL("Mistral AI", "Mistral"),
    OPENROUTER("OpenRouter", "OpenRouter"),
    LOCAL_SERVER("Local model (Ollama / LM Studio)", "Local model"),
    ;

    /** Whether requests go out to the internet with an API key (vs. a server on this computer). */
    val needsApiKey: Boolean get() = this != LOCAL_SERVER

    companion object {
        /** The providers this platform can offer: a local server only makes sense on a computer. */
        fun available(): List<AiProvider> = entries.filter { it != LOCAL_SERVER || localAiServerSupported() }

        fun fromName(name: String?): AiProvider =
            available().firstOrNull { it.name == name } ?: MISTRAL
    }
}
