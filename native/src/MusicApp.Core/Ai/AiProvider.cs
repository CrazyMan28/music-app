namespace MusicApp.Core.Ai;

/// <summary>
/// Which service answers when <see cref="AiEngine.Cloud"/> is selected (AiProvider.kt). All three speak the
/// OpenAI-style chat-completions API. Stored per device in <see cref="Settings.AppSettings.AiProvider"/>.
/// </summary>
public enum AiProvider { Mistral, OpenRouter, LocalServer }

/// <summary>Which AI powers Discover and "Name that song": a provider, or a model running on this computer (AiEngine).</summary>
public enum AiEngine { Cloud, OnDevice }

public static class AiProviderNames
{
    /// <summary>Full name for pickers and headings.</summary>
    public static string Label(this AiProvider provider) => provider switch
    {
        AiProvider.Mistral => "Mistral AI",
        AiProvider.OpenRouter => "OpenRouter",
        _ => "Local model (Ollama / LM Studio)",
    };

    /// <summary>Short name for inline copy ("Ask Mistral", "OpenRouter rejected the key").</summary>
    public static string ShortName(this AiProvider provider) => provider switch
    {
        AiProvider.Mistral => "Mistral",
        AiProvider.OpenRouter => "OpenRouter",
        _ => "Local model",
    };

    /// <summary>Whether requests go out to the internet with an API key (vs. a server on this computer).</summary>
    public static bool NeedsApiKey(this AiProvider provider) => provider != AiProvider.LocalServer;

    public static string Label(this AiEngine engine) => engine == AiEngine.Cloud ? "Cloud AI" : "On-device";
}

/// <summary>The <see cref="Settings.ISecretStore"/> names of the API keys (the old app's secure-prefs keys).</summary>
public static class AiSecretNames
{
    public const string MistralApiKey = "mistral_api_key";
    public const string OpenRouterApiKey = "openrouter_api_key";

    /// <summary>The key name for <paramref name="provider"/>, or null for the local server (it has none).</summary>
    public static string? For(AiProvider provider) => provider switch
    {
        AiProvider.Mistral => MistralApiKey,
        AiProvider.OpenRouter => OpenRouterApiKey,
        _ => null,
    };
}
