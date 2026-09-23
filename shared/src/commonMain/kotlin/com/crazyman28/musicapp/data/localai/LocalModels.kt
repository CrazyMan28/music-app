package com.crazyman28.musicapp.data.localai

/** How a model family expects a chat turn to be wrapped. */
enum class ChatFormat {
    CHATML, // Qwen, SmolLM: <|im_start|>role ... <|im_end|>
    PHI, // Phi-3/4: <|system|> ... <|end|>
    GEMMA, // Gemma: <start_of_turn>user ... <end_of_turn> (no system role)
    ;

    fun format(system: String, user: String): String = when (this) {
        CHATML -> "<|im_start|>system\n$system<|im_end|>\n<|im_start|>user\n$user<|im_end|>\n<|im_start|>assistant\n"
        PHI -> "<|system|>$system<|end|><|user|>$user<|end|><|assistant|>"
        GEMMA -> "<start_of_turn>user\n$system\n\n$user<end_of_turn>\n<start_of_turn>model\n"
    }

    companion object {
        /** Best guess for an imported file, from its name. */
        fun guessFromFileName(name: String): ChatFormat {
            val n = name.lowercase()
            return when {
                "gemma" in n -> GEMMA
                "phi" in n -> PHI
                else -> CHATML
            }
        }
    }
}

/** A downloadable on-device model (MediaPipe LLM Inference `.task` bundle). */
data class LocalModelSpec(
    val id: String,
    val name: String,
    val tagline: String,
    val sizeBytes: Long,
    val minRamGb: Int,
    val url: String,
    val fileName: String,
    val format: ChatFormat,
    val license: String,
    val recommended: Boolean = false,
    /** Context window the bundle was converted with (prompt + answer must fit). */
    val maxTokens: Int = 1280,
)

/**
 * Curated models that download without an account (Apache/MIT licensed, published by Google's
 * LiteRT community on Hugging Face). Anything else can be added via "Import model file".
 */
object LocalModelCatalog {
    private const val HF = "https://huggingface.co/litert-community"

    val models = listOf(
        LocalModelSpec(
            id = "qwen2.5-0.5b",
            name = "Qwen 2.5 · 0.5B",
            tagline = "Fastest and smallest. Good for quick picks on any phone.",
            sizeBytes = 546_660_344,
            minRamGb = 4,
            url = "$HF/Qwen2.5-0.5B-Instruct/resolve/main/Qwen2.5-0.5B-Instruct_multi-prefill-seq_q8_ekv1280.task",
            fileName = "Qwen2.5-0.5B-Instruct_multi-prefill-seq_q8_ekv1280.task",
            format = ChatFormat.CHATML,
            license = "Apache 2.0",
        ),
        LocalModelSpec(
            id = "qwen2.5-1.5b",
            name = "Qwen 2.5 · 1.5B",
            tagline = "Best balance - noticeably better recommendations, still quick.",
            sizeBytes = 1_597_913_616,
            minRamGb = 6,
            url = "$HF/Qwen2.5-1.5B-Instruct/resolve/main/Qwen2.5-1.5B-Instruct_multi-prefill-seq_q8_ekv1280.task",
            fileName = "Qwen2.5-1.5B-Instruct_multi-prefill-seq_q8_ekv1280.task",
            format = ChatFormat.CHATML,
            license = "Apache 2.0",
            recommended = true,
        ),
        LocalModelSpec(
            id = "phi-4-mini",
            name = "Phi-4 mini · 3.8B",
            tagline = "Highest quality and music knowledge. Needs a flagship phone.",
            sizeBytes = 3_944_275_882,
            minRamGb = 8,
            url = "$HF/Phi-4-mini-instruct/resolve/main/Phi-4-mini-instruct_multi-prefill-seq_q8_ekv1280.task",
            fileName = "Phi-4-mini-instruct_multi-prefill-seq_q8_ekv1280.task",
            format = ChatFormat.PHI,
            license = "MIT",
        ),
    )

    fun byId(id: String?): LocalModelSpec? = models.firstOrNull { it.id == id }
}

class LocalLlmException(message: String) : Exception(message)

/** A model file on disk that the on-device engine can load. */
data class InstalledModel(
    val id: String,
    val name: String,
    val filePath: String,
    val format: ChatFormat,
    val maxTokens: Int,
    /** Imported or downloaded from a custom URL rather than the catalog. */
    val custom: Boolean,
)
