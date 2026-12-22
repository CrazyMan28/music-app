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
    public string Url(string path) => $"{BaseUrl}/{path.TrimStart('/')}";

    /// <summary>Every header the request needs: the bearer key (when there is one) plus <see cref="ExtraHeaders"/>.</summary>
    public IReadOnlyDictionary<string, string> Headers()
    {
        var headers = new Dictionary<string, string>();
        if (ApiKey is not null) headers["Authorization"] = $"Bearer {ApiKey}";
        if (ExtraHeaders is not null)
            foreach (var (name, value) in ExtraHeaders) headers[name] = value;
        return headers;
    }

    /// <summary>Never shows the key: endpoints end up in logs and exception messages.</summary>
    public override string ToString() =>
        $"AiEndpoint(provider={Provider}, baseUrl={BaseUrl}, apiKey={(ApiKey is null ? "none" : "***")}, model={Model})";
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

    /// <summary>
    /// The endpoint for <paramref name="provider"/> from saved settings, or null when it isn't set up yet: no API
    /// key (Mistral, OpenRouter), or no model chosen (OpenRouter, local server). Mistral always has a model
    /// because it falls back to <see cref="DefaultMistralModel"/>.
    /// </summary>
    public static AiEndpoint? Resolve(AiProvider provider, AppSettings settings, ISecretStore secrets)
    {
        switch (provider)
        {
            case AiProvider.Mistral:
                var mistralKey = Key(secrets, AiSecretNames.MistralApiKey);
                if (mistralKey is null) return null;
                var model = string.IsNullOrWhiteSpace(settings.MistralModel) ? DefaultMistralModel : settings.MistralModel;
                return new AiEndpoint(provider, MistralBaseUrl, mistralKey, model);
            case AiProvider.OpenRouter:
                var key = Key(secrets, AiSecretNames.OpenRouterApiKey);
                return key is null || string.IsNullOrWhiteSpace(settings.OpenRouterModel)
                    ? null
                    : new AiEndpoint(provider, OpenRouterBaseUrl, key, settings.OpenRouterModel, OpenRouterHeaders);
            default:
                return string.IsNullOrWhiteSpace(settings.LocalServerModel)
                    ? null
                    : new AiEndpoint(provider, NormalizeBaseUrl(settings.LocalServerUrl ?? ""), null, settings.LocalServerModel);
        }
    }

    private static string? Key(ISecretStore secrets, string name) =>
        secrets.Get(name) is { } value && !string.IsNullOrWhiteSpace(value) ? value : null;

    /// <summary>
    /// An endpoint for testing a value the user typed but may not have saved: an API key for
    /// Mistral/OpenRouter, a server URL for the local server.
    /// </summary>
    public static AiEndpoint ForConnectionTest(AiProvider provider, string keyOrUrl) => provider switch
    {
        AiProvider.Mistral => new AiEndpoint(provider, MistralBaseUrl, keyOrUrl.Trim(), ""),
        AiProvider.OpenRouter => new AiEndpoint(provider, OpenRouterBaseUrl, keyOrUrl.Trim(), "", OpenRouterHeaders),
        _ => new AiEndpoint(provider, NormalizeBaseUrl(keyOrUrl), null, ""),
    };

    /// <summary>
    /// Turns what a user might type ("localhost:11434", "http://127.0.0.1:1234/", "http://pc:11434/v1") into a
    /// base URL: adds http:// when there's no scheme, drops trailing slashes, and adds /v1 when no path was given
    /// (Ollama and LM Studio both serve the OpenAI API there).
    /// </summary>
    public static string NormalizeBaseUrl(string raw)
    {
        var url = raw.Trim().TrimEnd('/');
        if (url.Length == 0) return OllamaUrl;
        if (!url.Contains("://", StringComparison.Ordinal)) url = "http://" + url;
        var afterScheme = url[(url.IndexOf("://", StringComparison.Ordinal) + 3)..];
        if (!afterScheme.Contains('/', StringComparison.Ordinal)) url += "/v1";
        return url;
    }

    /// <summary>Which well-known local server <paramref name="baseUrl"/> points at, judged by its port.</summary>
    public static LocalServerKind LocalServerKindOf(string baseUrl)
    {
        var start = baseUrl.IndexOf("://", StringComparison.Ordinal);
        var rest = start < 0 ? baseUrl : baseUrl[(start + 3)..];
        var slash = rest.IndexOf('/', StringComparison.Ordinal);
        var hostPort = slash < 0 ? rest : rest[..slash];
        var colon = hostPort.LastIndexOf(':');
        return (colon < 0 ? "" : hostPort[(colon + 1)..]) switch
        {
            "11434" => LocalServerKind.Ollama,
            "1234" => LocalServerKind.LmStudio,
            _ => LocalServerKind.Other,
        };
    }

    public static string Label(this LocalServerKind kind) => kind switch
    {
        LocalServerKind.Ollama => "Ollama",
        LocalServerKind.LmStudio => "LM Studio",
        _ => "the local AI server",
    };
}
