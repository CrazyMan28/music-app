namespace MusicApp.Core.Ai;

/// <summary>The prompt template a model was trained on (LocalModels.kt ChatFormat).</summary>
public enum ChatFormat { ChatMl, Phi, Gemma }

public static class ChatFormats
{
    /// <summary>One system + user turn, ending where the model starts its answer.</summary>
    public static string Format(this ChatFormat format, string system, string user) => format switch
    {
        ChatFormat.Phi => $"<|system|>{system}<|end|><|user|>{user}<|end|><|assistant|>",
        // Gemma has no system role: the instructions go first in the user turn.
        ChatFormat.Gemma => $"<start_of_turn>user\n{system}\n\n{user}<end_of_turn>\n<start_of_turn>model\n",
        _ => $"<|im_start|>system\n{system}<|im_end|>\n<|im_start|>user\n{user}<|im_end|>\n<|im_start|>assistant\n",
    };

    /// <summary>Text that ends the model's turn; generation stops there.</summary>
    public static IReadOnlyList<string> StopStrings(this ChatFormat format) => format switch
    {
        ChatFormat.Phi => ["<|end|>", "<|endoftext|>"],
        ChatFormat.Gemma => ["<end_of_turn>"],
        _ => ["<|im_end|>", "<|endoftext|>"],
    };

    /// <summary>The format of an imported file, from its name (gemma, phi, else ChatML).</summary>
    public static ChatFormat GuessFromFileName(string fileName)
    {
        var name = fileName.ToLowerInvariant();
        if (name.Contains("gemma", StringComparison.Ordinal)) return ChatFormat.Gemma;
        if (name.Contains("phi", StringComparison.Ordinal)) return ChatFormat.Phi;
        return ChatFormat.ChatMl;
    }

    /// <summary>The name the old app wrote in <c>.meta.json</c> sidecars ("CHATML", "PHI", "GEMMA").</summary>
    public static string StorageName(this ChatFormat format) => format switch
    {
        ChatFormat.Phi => "PHI",
        ChatFormat.Gemma => "GEMMA",
        _ => "CHATML",
    };

    public static ChatFormat? ParseStorageName(string? name) => name switch
    {
        "CHATML" => ChatFormat.ChatMl,
        "PHI" => ChatFormat.Phi,
        "GEMMA" => ChatFormat.Gemma,
        _ => null,
    };
}

/// <summary>A downloadable model (LocalModels.kt LocalModelSpec), plus the file's SHA-256 when it is known.</summary>
/// <param name="MinRamGb">Computer memory it needs to run well, for "may be too big" hints.</param>
/// <param name="MaxTokens">Context window: prompt and answer must fit.</param>
public sealed record LocalModelSpec(
    string Id,
    string Name,
    string Tagline,
    long SizeBytes,
    int MinRamGb,
    string Url,
    string FileName,
    ChatFormat Format,
    string License,
    string? Sha256,
    bool Recommended = false,
    int MaxTokens = 4096);

/// <summary>A model file in the models folder. <paramref name="Id"/> is the catalog id, or the file name for a custom model.</summary>
public sealed record InstalledModel(string Id, string Name, string FilePath, ChatFormat Format, int MaxTokens, bool Custom);

/// <summary>
/// The computer catalog (LocalModelCatalog.gguf): GGUF files for llama.cpp that download without an account,
/// with the old PC app's ids and file names, so models it downloaded are found where they are. The phone's
/// catalog uses different ids, so a pick synced from a phone never points at a computer file.
/// </summary>
public static class LocalModelCatalog
{
    private const string HuggingFace = "https://huggingface.co";

    public static IReadOnlyList<LocalModelSpec> Gguf { get; } =
    [
        new("qwen2.5-0.5b-gguf", "Qwen 2.5 · 0.5B", "Fastest and smallest. Answers in seconds on any computer.",
            491_400_032, 4,
            $"{HuggingFace}/Qwen/Qwen2.5-0.5B-Instruct-GGUF/resolve/main/qwen2.5-0.5b-instruct-q4_k_m.gguf",
            "qwen2.5-0.5b-instruct-q4_k_m.gguf", ChatFormat.ChatMl, "Apache 2.0",
            "74a4da8c9fdbcd15bd1f6d01d621410d31c6fc00986f5eb687824e7b93d7a9db"),
        new("qwen2.5-1.5b-gguf", "Qwen 2.5 · 1.5B", "Best balance - noticeably better recommendations, still quick.",
            1_117_320_736, 8,
            $"{HuggingFace}/Qwen/Qwen2.5-1.5B-Instruct-GGUF/resolve/main/qwen2.5-1.5b-instruct-q4_k_m.gguf",
            "qwen2.5-1.5b-instruct-q4_k_m.gguf", ChatFormat.ChatMl, "Apache 2.0",
            "6a1a2eb6d15622bf3c96857206351ba97e1af16c30d7a74ee38970e434e9407e", Recommended: true),
        new("phi-4-mini-gguf", "Phi-4 mini · 3.8B", "Highest quality and music knowledge. Slower; best with 16 GB RAM.",
            2_491_874_688, 12,
            $"{HuggingFace}/bartowski/microsoft_Phi-4-mini-instruct-GGUF/resolve/main/microsoft_Phi-4-mini-instruct-Q4_K_M.gguf",
            "microsoft_Phi-4-mini-instruct-Q4_K_M.gguf", ChatFormat.Phi, "MIT",
            "01999f17c39cc3074afae5e9c539bc82d45f2dd7faa3917c66cbef76fce8c0c2"),
    ];
}
