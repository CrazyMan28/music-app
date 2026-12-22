namespace MusicApp.Core.Ai;

/// <summary>A failure of the on-device AI, with a message meant for the user.</summary>
public sealed class LocalLlmException : Exception
{
    public LocalLlmException() { }
    public LocalLlmException(string message) : base(message) { }
    public LocalLlmException(string message, Exception inner) : base(message, inner) { }
}

/// <summary>llama.cpp's native library (or one it needs) couldn't be loaded.</summary>
public sealed class LlamaNativeLibraryException : Exception
{
    public LlamaNativeLibraryException() { }
    public LlamaNativeLibraryException(string message) : base(message) { }
    public LlamaNativeLibraryException(string message, Exception inner) : base(message, inner) { }
}

/// <summary>One answer to generate. <see cref="Prompt"/> is already in the model's chat format.</summary>
public sealed record LlamaRequest(string Prompt, int MaxTokens, float Temperature, int TopK, IReadOnlyList<string> Stop);

/// <summary>Loads GGUF models into a native inference engine; swappable so the engine logic is testable without one.</summary>
public interface ILlamaBackend
{
    /// <summary>Loads <paramref name="path"/> with room for <paramref name="contextTokens"/> (prompt + answer). Slow and memory hungry.</summary>
    ILlamaSession Load(string path, int contextTokens);
}

/// <summary>One loaded model. Not thread-safe: one generation at a time.</summary>
public interface ILlamaSession : IDisposable
{
    /// <summary>Writes an answer, passing each piece of text to <paramref name="onToken"/>, until a limit, a stop string, the end of the turn or cancellation.</summary>
    Task GenerateAsync(LlamaRequest request, Action<string> onToken, CancellationToken ct);
}

/// <summary>Runs a downloaded model on this computer.</summary>
public interface IOnDeviceAi
{
    Task<string> GenerateAsync(InstalledModel model, string system, string user, CancellationToken ct = default);

    /// <summary>Frees the model in <paramref name="filePath"/> if it is loaded, returning once it is freed: call before deleting the file.</summary>
    Task ReleaseAsync(string filePath);

    /// <summary>Frees the loaded model soon (another one was picked).</summary>
    void Unload();
}

public sealed record OnDeviceAiOptions
{
    /// <summary>How long a model stays loaded after an answer. Default two minutes.</summary>
    public TimeSpan? IdleUnload { get; init; }

    /// <summary>Which help to give when the native engine can't start. Default: the current OS.</summary>
    public bool? IsWindows { get; init; }
}

public sealed class OnDeviceAiEngine(ILlamaBackend backend, OnDeviceAiOptions? options = null) : IOnDeviceAi, IDisposable
{
    public Task<string> GenerateAsync(InstalledModel model, string system, string user, CancellationToken ct = default) => throw new NotImplementedException();
    public Task ReleaseAsync(string filePath) => throw new NotImplementedException();
    public void Unload() => throw new NotImplementedException();
    public void Dispose() => throw new NotImplementedException();
    internal object Unused => (backend, options);
}

/// <summary>llama.cpp through LLamaSharp and its CPU backend (Windows x64, Linux x64).</summary>
public sealed class LlamaSharpBackend : ILlamaBackend
{
    public ILlamaSession Load(string path, int contextTokens) => throw new NotImplementedException();
}
