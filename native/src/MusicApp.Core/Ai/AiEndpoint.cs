using MusicApp.Core.Settings;

namespace MusicApp.Core.Ai;

/// <summary>
/// Where a chat-completions request goes and how it is signed, for one <see cref="AiProvider"/> (AiEndpoint.kt).
/// </summary>
/// <param name="BaseUrl">Base URL without a trailing slash, ending at the API version (".../v1").</param>
/// <param name="Model">Model id to send; blank only for an endpoint built to test a connection.</param>
public sealed record AiEndpoint(
    AiProvider Provider,
    string BaseUrl,
    string? ApiKey,
    string Model,
    IReadOnlyDictionary<string, string>? ExtraHeaders = null)
{
    public string Url(string path) => throw new NotImplementedException();

    /// <summary>Every header the request needs: the bearer key (when there is one) plus <see cref="ExtraHeaders"/>.</summary>
    public IReadOnlyDictionary<string, string> Headers() => throw new NotImplementedException();

    public override string ToString() => throw new NotImplementedException();
}

public enum LocalServerKind { Ollama, LmStudio, Other }

public static class AiEndpoints
{
    public const string MistralBaseUrl = "https://api.mistral.ai/v1";
    public const string OpenRouterBaseUrl = "https://openrouter.ai/api/v1";
    public const string OllamaUrl = "http://localhost:11434/v1";
    public const string LmStudioUrl = "http://localhost:1234/v1";
    public const string DefaultMistralModel = "mistral-small-latest";

    /// <summary>OpenRouter's app attribution headers (https://openrouter.ai/docs/api-reference/overview).</summary>
    public static readonly IReadOnlyDictionary<string, string> OpenRouterHeaders = new Dictionary<string, string>
    {
        ["HTTP-Referer"] = "https://github.com/CrazyMan28/music-app",
        ["X-Title"] = "MusicApp",
    };

    public static AiEndpoint? Resolve(AiProvider provider, AppSettings settings, ISecretStore secrets) => throw new NotImplementedException();

    public static AiEndpoint ForConnectionTest(AiProvider provider, string keyOrUrl) => throw new NotImplementedException();

    public static string NormalizeBaseUrl(string raw) => throw new NotImplementedException();

    public static LocalServerKind LocalServerKindOf(string baseUrl) => throw new NotImplementedException();

    public static string Label(this LocalServerKind kind) => throw new NotImplementedException();
}
