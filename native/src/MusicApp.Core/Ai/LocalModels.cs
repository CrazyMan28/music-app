namespace MusicApp.Core.Ai;

/// <summary>The prompt template a model was trained on (LocalModels.kt ChatFormat).</summary>
public enum ChatFormat { ChatMl, Phi, Gemma }

public static class ChatFormats
{
    /// <summary>One system + user turn, ending where the model starts its answer.</summary>
    public static string Format(this ChatFormat format, string system, string user) => throw new NotImplementedException();

    /// <summary>Text that ends the model's turn; generation stops there.</summary>
    public static IReadOnlyList<string> StopStrings(this ChatFormat format) => throw new NotImplementedException();

    /// <summary>The format of an imported file, from its name (gemma, phi, else ChatML).</summary>
    public static ChatFormat GuessFromFileName(string fileName) => throw new NotImplementedException();

    /// <summary>The name the old app wrote in <c>.meta.json</c> sidecars ("CHATML", "PHI", "GEMMA").</summary>
    public static string StorageName(this ChatFormat format) => throw new NotImplementedException();

    public static ChatFormat? ParseStorageName(string? name) => throw new NotImplementedException();
}

/// <summary>A downloadable model (LocalModels.kt LocalModelSpec), plus the file's SHA-256 when it is known.</summary>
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

/// <summary>The computer catalog: GGUF files for llama.cpp, the same ids and file names as the old PC app.</summary>
public static class LocalModelCatalog
{
    public static IReadOnlyList<LocalModelSpec> Gguf { get; } = [];
}
