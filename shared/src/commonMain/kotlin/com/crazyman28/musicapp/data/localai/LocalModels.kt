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

    /** Text that ends the model's turn; generation stops at the first one (llama.cpp needs these spelled out). */
    val stopStrings: List<String>
        get() = when (this) {
            CHATML -> listOf("<|im_end|>", "<|endoftext|>")
            PHI -> listOf("<|end|>", "<|endoftext|>")
            GEMMA -> listOf("<end_of_turn>")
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

/** The engine that runs on-device models on this platform, and the model files it can load. */
enum class ModelRuntime(val extensions: Set<String>, val fileLabel: String) {
    /** Android: Google's MediaPipe LLM Inference. */
    MEDIAPIPE(setOf("task", "litertlm"), "MediaPipe .task or .litertlm"),

    /** Windows and Linux: llama.cpp, embedded through java-llama.cpp. */
    LLAMA_CPP(setOf("gguf"), "GGUF (.gguf)"),
}

/** Which [ModelRuntime] this platform runs. */
expect fun platformModelRuntime(): ModelRuntime

/** A downloadable on-device model: a MediaPipe `.task` bundle on phones, a GGUF file on computers. */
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
 * Curated models that download without an account (Apache/MIT licensed, on Hugging Face). Phones
 * get Google's LiteRT community `.task` bundles, computers the matching GGUF files for llama.cpp;
 * [models] is the list for this platform. Anything else can be added via "Import model file".
 */
object LocalModelCatalog {
    private const val HF = "https://huggingface.co"
    private const val LITERT = "$HF/litert-community"

    /** Android: MediaPipe LLM Inference bundles, converted with a 1280-token context. */
    val mediaPipe = listOf(
        LocalModelSpec(
            id = "qwen2.5-0.5b",
            name = "Qwen 2.5 · 0.5B",
            tagline = "Fastest and smallest. Good for quick picks on any phone.",
            sizeBytes = 546_660_344,
            minRamGb = 4,
            url = "$LITERT/Qwen2.5-0.5B-Instruct/resolve/main/Qwen2.5-0.5B-Instruct_multi-prefill-seq_q8_ekv1280.task",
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
            url = "$LITERT/Qwen2.5-1.5B-Instruct/resolve/main/Qwen2.5-1.5B-Instruct_multi-prefill-seq_q8_ekv1280.task",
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
            url = "$LITERT/Phi-4-mini-instruct/resolve/main/Phi-4-mini-instruct_multi-prefill-seq_q8_ekv1280.task",
            fileName = "Phi-4-mini-instruct_multi-prefill-seq_q8_ekv1280.task",
            format = ChatFormat.PHI,
            license = "MIT",
        ),
    )

    /**
     * Windows and Linux: 4-bit (Q4_K_M) GGUF files for llama.cpp, from the model makers' own
     * repositories where they publish one. Ids differ from [mediaPipe] on purpose: the active model
     * pick is per device, and a phone id must never resolve to a computer file or the other way round.
     */
    val gguf = listOf(
        LocalModelSpec(
            id = "qwen2.5-0.5b-gguf",
            name = "Qwen 2.5 · 0.5B",
            tagline = "Fastest and smallest. Answers in seconds on any computer.",
            sizeBytes = 491_400_032,
            minRamGb = 4,
            url = "$HF/Qwen/Qwen2.5-0.5B-Instruct-GGUF/resolve/main/qwen2.5-0.5b-instruct-q4_k_m.gguf",
            fileName = "qwen2.5-0.5b-instruct-q4_k_m.gguf",
            format = ChatFormat.CHATML,
            license = "Apache 2.0",
            maxTokens = 4096,
        ),
        LocalModelSpec(
            id = "qwen2.5-1.5b-gguf",
            name = "Qwen 2.5 · 1.5B",
            tagline = "Best balance - noticeably better recommendations, still quick.",
            sizeBytes = 1_117_320_736,
            minRamGb = 8,
            url = "$HF/Qwen/Qwen2.5-1.5B-Instruct-GGUF/resolve/main/qwen2.5-1.5b-instruct-q4_k_m.gguf",
            fileName = "qwen2.5-1.5b-instruct-q4_k_m.gguf",
            format = ChatFormat.CHATML,
            license = "Apache 2.0",
            recommended = true,
            maxTokens = 4096,
        ),
        LocalModelSpec(
            id = "phi-4-mini-gguf",
            name = "Phi-4 mini · 3.8B",
            tagline = "Highest quality and music knowledge. Slower; best with 16 GB RAM.",
            sizeBytes = 2_491_874_688,
            minRamGb = 12,
            url = "$HF/bartowski/microsoft_Phi-4-mini-instruct-GGUF/resolve/main/microsoft_Phi-4-mini-instruct-Q4_K_M.gguf",
            fileName = "microsoft_Phi-4-mini-instruct-Q4_K_M.gguf",
            format = ChatFormat.PHI,
            license = "MIT",
            maxTokens = 4096,
        ),
    )

    val runtime: ModelRuntime get() = platformModelRuntime()

    /** The catalog for this platform. */
    val models: List<LocalModelSpec>
        get() = when (runtime) {
            ModelRuntime.MEDIAPIPE -> mediaPipe
            ModelRuntime.LLAMA_CPP -> gguf
        }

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
