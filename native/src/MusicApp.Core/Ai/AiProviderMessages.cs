using System.Text.RegularExpressions;

namespace MusicApp.Core.Ai;

/// <summary>
/// Friendly, provider-specific error copy shared by the chat client, Settings and the AI screens
/// (AiProviderMessages.kt, word for word).
/// </summary>
public static partial class AiProviderMessages
{
    /// <summary>What a PC calls itself in copy (DeviceInfo.desktop.kt <c>thisDeviceNoun</c>).</summary>
    public const string ThisDeviceNoun = "computer";

    /// <summary>What to do when <paramref name="provider"/> is selected but not set up yet.</summary>
    public static string NotConfigured(AiProvider provider) => provider switch
    {
        AiProvider.Mistral => "Set your Mistral API key in Settings first.",
        AiProvider.OpenRouter => "Add your OpenRouter key in Settings and test it - that also picks a free model.",
        _ => "Connect your local model in Settings: start Ollama or LM Studio, then press Test connection.",
    };

    /// <summary>Banner copy for an AI screen when <paramref name="provider"/> isn't set up; <paramref name="offerOnDevice"/> adds the on-device route.</summary>
    public static string SetupHint(AiProvider provider, bool offerOnDevice)
    {
        var first = provider switch
        {
            AiProvider.Mistral => "Add your Mistral API key in Settings",
            AiProvider.OpenRouter => "Add your OpenRouter key in Settings (it has free models)",
            _ => "Start Ollama or LM Studio on this computer and connect it in Settings",
        };
        return offerOnDevice ? $"{first}, or download a model to run AI offline on this {ThisDeviceNoun}." : $"{first}.";
    }

    /// <summary><paramref name="endpoint"/> answered with a non-2xx status. <paramref name="body"/> is the response text, used for a few known cases.</summary>
    public static string HttpError(AiEndpoint endpoint, int code, string body = "")
    {
        var name = endpoint.Provider.ShortName();
        switch (endpoint.Provider)
        {
            case AiProvider.Mistral:
                return code switch
                {
                    401 or 403 => $"Mistral rejected the API key (HTTP {code}). Check it in Settings, or make a new one at console.mistral.ai/api-keys.",
                    402 => "Mistral needs credit for API use (HTTP 402). Add credit in console.mistral.ai under Billing, or switch to OpenRouter's free models.",
                    429 => "Mistral rate limit reached - wait a moment and try again.",
                    >= 500 and <= 599 => $"Mistral is having trouble right now (HTTP {code}).",
                    _ => $"Mistral request failed (HTTP {code}){ShortDetail(body)}.",
                };
            case AiProvider.OpenRouter:
                return code switch
                {
                    401 or 403 => $"OpenRouter rejected the API key (HTTP {code}). Check it in Settings, or create a new one at openrouter.ai/keys.",
                    402 => "Your OpenRouter account is out of credits. Pick a model ending in \":free\" in Settings.",
                    404 when body.Contains("support tool use", StringComparison.OrdinalIgnoreCase) =>
                        $"The OpenRouter model \"{endpoint.Model}\" can't use tools, which library chat needs. Pick another model in Settings.",
                    404 => $"OpenRouter doesn't have the model \"{endpoint.Model}\" any more. Test your key in Settings and pick another one.",
                    429 => "OpenRouter's limit for this model is reached (free models have a daily cap). Wait a bit or pick another free model in Settings.",
                    >= 500 and <= 599 => $"OpenRouter or the model's host is having trouble right now (HTTP {code}). Try again or pick another model.",
                    _ => $"OpenRouter request failed (HTTP {code}){ShortDetail(body)}.",
                };
            default:
                var server = AiEndpoints.LocalServerKindOf(endpoint.BaseUrl);
                var mentionsModel = body.Contains("model", StringComparison.OrdinalIgnoreCase);
                if (code == 404 && mentionsModel && server == LocalServerKind.Ollama)
                    return $"Ollama doesn't have \"{endpoint.Model}\". Run `ollama pull {endpoint.Model}` or pick another model in Settings.";
                if (code == 404 && mentionsModel)
                    return $"{Capitalize(server.Label())} doesn't have \"{endpoint.Model}\" loaded. Load it or pick another model in Settings.";
                if (code == 404)
                    return $"{endpoint.BaseUrl} isn't an OpenAI-compatible address. For Ollama use {AiEndpoints.OllamaUrl}, for LM Studio {AiEndpoints.LmStudioUrl}.";
                if (code == 429) return $"{name} is busy - wait a moment and try again.";
                return $"{Capitalize(server.Label())} couldn't answer (HTTP {code}){ShortDetail(body)}.";
        }
    }

    /// <summary>The request never got an answer (connection refused, DNS, timeout...).</summary>
    public static string NetworkError(AiEndpoint endpoint, Exception cause)
    {
        // Our own request timeout (the caller didn't cancel): the server was reached but is slow.
        if (cause is OperationCanceledException or TimeoutException)
        {
            return endpoint.Provider == AiProvider.LocalServer
                ? "The local AI server took too long to answer. A big model may still be loading - try again, or pick a smaller model."
                : $"{endpoint.Provider.ShortName()} took too long to answer. Try again.";
        }
        if (endpoint.Provider == AiProvider.LocalServer)
        {
            return AiEndpoints.LocalServerKindOf(endpoint.BaseUrl) switch
            {
                LocalServerKind.Ollama => "Ollama isn't running - start it, or install it from ollama.com/download.",
                LocalServerKind.LmStudio => "LM Studio's server isn't running - open LM Studio, go to the Developer tab and start the server.",
                _ => $"Can't reach the local AI server at {endpoint.BaseUrl} - check that it's running.",
            };
        }
        var detail = string.IsNullOrEmpty(cause.Message) ? cause.GetType().Name : cause.Message.TrimEnd('.', ' ');
        return $"Couldn't reach {endpoint.Provider.ShortName()}: {detail}. Check your internet connection.";
    }

    /// <summary>
    /// A saved value the request couldn't even be built from: a key with characters a header can't carry, or a local
    /// server address that isn't an http(s) URL. Null for any other failure. Never repeats the key.
    /// </summary>
    public static string? BadSavedValue(AiEndpoint endpoint, Exception e) => e switch
    {
        UriFormatException or NotSupportedException =>
            $"{endpoint.BaseUrl} isn't a web address the app can use. Fix the local server address in Settings (for example {AiEndpoints.OllamaUrl}).",
        FormatException =>
            $"The saved {endpoint.Provider.ShortName()} API key isn't valid (it has spaces, commas or line breaks in it). Paste it again in Settings.",
        _ => null,
    };

    /// <summary>The server answered 2xx but without a usable message.</summary>
    public static string NoContent(AiProvider provider) => $"{provider.ShortName()} returned no answer. Try again.";

    /// <summary>The answer wasn't the JSON the app asked for.</summary>
    public static string Unreadable(AiProvider provider) => provider == AiProvider.LocalServer
        ? "The local model gave an answer the app couldn't read. Try again or rephrase - bigger models are more reliable."
        : $"Couldn't understand {provider.ShortName()}'s response. Try rephrasing.";

    private static string ShortDetail(string body)
    {
        var text = Whitespace().Replace(body.Trim(), " ");
        if (text.Length > 160) text = text[..160];
        text = text.TrimEnd('.', ' ');
        return text.Length == 0 ? "" : ": " + text;
    }

    private static string Capitalize(string s) => s.Length == 0 ? s : char.ToUpperInvariant(s[0]) + s[1..];

    [GeneratedRegex(@"\s+")]
    private static partial Regex Whitespace();
}
