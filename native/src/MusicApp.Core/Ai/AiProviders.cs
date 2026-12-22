using System.Text;
using System.Text.Json;
using System.Text.Json.Nodes;
using System.Text.Json.Serialization;
using MusicApp.Core.Settings;

namespace MusicApp.Core.Ai;

/// <summary>A chat-completions request (MistralModels.kt <c>ChatCompletionRequest</c>).</summary>
/// <param name="ResponseFormat">"json_object" for JSON mode, or null to let the model answer in text or tool calls.</param>
public sealed record ChatCompletionRequest(
    string Model,
    IReadOnlyList<ChatMessage> Messages,
    double Temperature = 0.3,
    string? ResponseFormat = null,
    IReadOnlyList<ChatTool>? Tools = null,
    string? ToolChoice = null);

/// <summary>How a completion went: the assistant message, or what to tell the user (with the HTTP status when there was one).</summary>
public sealed record AiCompletion(ChatMessage? Message, string? Error, int? Status = null)
{
    public static AiCompletion Answered(ChatMessage message) => new(message, null);
    public static AiCompletion Failed(string error, int? status = null) => new(null, error, status);
}

/// <summary>One AI service: how its endpoint is set up, how a typed key or URL is tested, and how a request is sent.</summary>
public interface IAiProvider
{
    AiProvider Kind { get; }

    /// <summary>The endpoint from saved settings, or null while it isn't set up (see <see cref="AiEndpoints.Resolve"/>).</summary>
    AiEndpoint? ResolveEndpoint(AppSettings settings, ISecretStore secrets);

    /// <summary>Checks a value the user typed (an API key, or a server URL for the local server) and lists the usable models.</summary>
    Task<AiResult<AiConnectionInfo>> TestConnectionAsync(string keyOrUrl, CancellationToken ct = default);

    /// <summary>Posts a chat completion. Never throws for HTTP or network failures; throws only when <paramref name="ct"/> is cancelled.</summary>
    Task<AiCompletion> CompleteAsync(AiEndpoint endpoint, ChatCompletionRequest request, CancellationToken ct = default);
}

/// <summary>
/// The OpenAI-compatible HTTP plumbing every provider shares (MistralClientImpl.kt): bodies are encoded and
/// decoded here, null fields are left out, a server that rejects JSON mode is retried once without it, and
/// failures come back as the <see cref="AiProviderMessages"/> words. API keys only ever go into headers.
/// </summary>
public abstract class OpenAiCompatibleProvider : IAiProvider
{
    internal static readonly JsonSerializerOptions Json = new()
    {
        DefaultIgnoreCondition = JsonIgnoreCondition.WhenWritingNull,
        // Quotes as \" and non-ASCII text as it is, like the old app's kotlinx encoder (not \u0022 / \u00E9).
        Encoder = System.Text.Encodings.Web.JavaScriptEncoder.UnsafeRelaxedJsonEscaping,
    };

    private readonly HttpClient _http;
    private readonly TimeSpan _timeout;

    protected OpenAiCompatibleProvider(HttpClient http, TimeSpan timeout)
    {
        _http = http;
        _timeout = timeout;
    }

    public abstract AiProvider Kind { get; }

    public virtual AiEndpoint? ResolveEndpoint(AppSettings settings, ISecretStore secrets) => AiEndpoints.Resolve(Kind, settings, secrets);

    public async Task<AiResult<AiConnectionInfo>> TestConnectionAsync(string keyOrUrl, CancellationToken ct = default)
    {
        var endpoint = AiEndpoints.ForConnectionTest(Kind, keyOrUrl);
        try
        {
            return await TestAsync(endpoint, ct).ConfigureAwait(false);
        }
        catch (Exception e) when (IsNetworkFailure(e, ct))
        {
            return AiResult<AiConnectionInfo>.Failure(AiProviderMessages.NetworkError(endpoint, e));
        }
        catch (Exception e) when (AiProviderMessages.BadSavedValue(endpoint, e) is { } problem)
        {
            return AiResult<AiConnectionInfo>.Failure(problem);
        }
    }

    /// <summary>The provider's own connection test; network failures are mapped by the caller.</summary>
    protected abstract Task<AiResult<AiConnectionInfo>> TestAsync(AiEndpoint endpoint, CancellationToken ct);

    public async Task<AiCompletion> CompleteAsync(AiEndpoint endpoint, ChatCompletionRequest request, CancellationToken ct = default)
    {
        try
        {
            var (status, body) = await PostAsync(endpoint, request, ct).ConfigureAwait(false);
            // Some OpenAI-compatible servers (LM Studio among them) reject response_format json_object; the
            // prompts already ask for bare JSON, so such a 400 is retried once without it.
            if (status == 400 && request.ResponseFormat is not null && body.Contains("response_format", StringComparison.Ordinal))
                (status, body) = await PostAsync(endpoint, request with { ResponseFormat = null }, ct).ConfigureAwait(false);
            if (status is < 200 or > 299) return AiCompletion.Failed(AiProviderMessages.HttpError(endpoint, status, body), status);
            return ParseCompletion(body) is { } message
                ? AiCompletion.Answered(message)
                : AiCompletion.Failed(AiProviderMessages.NoContent(endpoint.Provider));
        }
        catch (Exception e) when (IsNetworkFailure(e, ct))
        {
            return AiCompletion.Failed(AiProviderMessages.NetworkError(endpoint, e));
        }
        catch (Exception e) when (AiProviderMessages.BadSavedValue(endpoint, e) is { } problem)
        {
            return AiCompletion.Failed(problem);
        }
    }

    /// <summary>GETs <paramref name="path"/>, signed for <paramref name="endpoint"/>; returns the status and body text.</summary>
    protected async Task<(int Status, string Body)> GetAsync(AiEndpoint endpoint, string path, CancellationToken ct)
    {
        using var request = new HttpRequestMessage(HttpMethod.Get, endpoint.Url(path));
        return await SendAsync(endpoint, request, ct).ConfigureAwait(false);
    }

    private async Task<(int, string)> PostAsync(AiEndpoint endpoint, ChatCompletionRequest request, CancellationToken ct)
    {
        using var message = new HttpRequestMessage(HttpMethod.Post, endpoint.Url("chat/completions"))
        {
            Content = new StringContent(Encode(request), Encoding.UTF8, "application/json"),
        };
        return await SendAsync(endpoint, message, ct).ConfigureAwait(false);
    }

    private async Task<(int, string)> SendAsync(AiEndpoint endpoint, HttpRequestMessage request, CancellationToken ct)
    {
        if (request.RequestUri is not { Scheme: "http" or "https" }) throw new NotSupportedException("Only http and https addresses are supported.");
        foreach (var (name, value) in endpoint.Headers())
        {
            // Not AuthenticationHeaderValue.Parse: its FormatException quotes the whole header, key and all.
            if (name == "Authorization" && endpoint.ApiKey is { } key && !ApiKeyCharacters.AreValid(key))
                throw new FormatException(ApiKeyCharacters.Message);
            request.Headers.TryAddWithoutValidation(name, value);
        }
        using var timeout = CancellationTokenSource.CreateLinkedTokenSource(ct);
        timeout.CancelAfter(_timeout);
        using var response = await _http.SendAsync(request, HttpCompletionOption.ResponseContentRead, timeout.Token).ConfigureAwait(false);
        var body = await response.Content.ReadAsStringAsync(timeout.Token).ConfigureAwait(false);
        return ((int)response.StatusCode, body);
    }

    /// <summary>The request body: model, messages, temperature, response_format, tools, tool_choice - nulls left out.</summary>
    internal static string Encode(ChatCompletionRequest request)
    {
        var body = new JsonObject
        {
            ["model"] = request.Model,
            ["messages"] = JsonSerializer.SerializeToNode(request.Messages, Json),
            ["temperature"] = request.Temperature,
        };
        if (request.ResponseFormat is not null) body["response_format"] = new JsonObject { ["type"] = request.ResponseFormat };
        if (request.Tools is { Count: > 0 }) body["tools"] = JsonSerializer.SerializeToNode(request.Tools, Json);
        if (request.ToolChoice is not null) body["tool_choice"] = request.ToolChoice;
        return body.ToJsonString(Json);
    }

    /// <summary>The first choice's message, or null when the body has none. Lenient: a missing tool-call type is "function", object arguments become JSON text.</summary>
    internal static ChatMessage? ParseCompletion(string body)
    {
        if (LenientJson.ParseObject(body)?["choices"] is not JsonArray { Count: > 0 } choices) return null;
        if ((choices[0] as JsonObject)?["message"] is not JsonObject message) return null;
        List<ToolCall>? calls = null;
        if (message["tool_calls"] is JsonArray array)
        {
            calls = [];
            foreach (var call in array.OfType<JsonObject>())
            {
                if (call["function"] is not JsonObject function || function.String("name") is not { } name) continue;
                var arguments = function["arguments"] switch
                {
                    JsonValue v when v.GetValueKind() == JsonValueKind.String => v.GetValue<string>(),
                    null => "{}",
                    var other => other.ToJsonString(),
                };
                calls.Add(new ToolCall(call.String("id") ?? $"call_{calls.Count}", call.String("type") ?? "function", new ToolFunctionCall(name, arguments)));
            }
            if (calls.Count == 0) calls = null;
        }
        return new ChatMessage(message.String("role") ?? "assistant", Content(message["content"]), calls);
    }

    /// <summary>Text content; reasoning models (Magistral) send a list of chunks, whose "text" chunks are the answer.</summary>
    private static string? Content(JsonNode? content)
    {
        if (content is not JsonArray chunks) return content is JsonValue v && v.GetValueKind() == JsonValueKind.String ? v.GetValue<string>() : null;
        var text = string.Concat(chunks.OfType<JsonObject>().Where(c => c.String("type") == "text").Select(c => c.String("text")));
        return text.Length == 0 ? null : text;
    }

    /// <summary>A failure to talk to the server (refused, DNS, TLS, our own timeout) as opposed to the caller cancelling.</summary>
    protected static bool IsNetworkFailure(Exception e, CancellationToken ct) =>
        !ct.IsCancellationRequested && e is HttpRequestException or IOException or OperationCanceledException;
}

/// <summary>Mistral (api.mistral.ai): a bearer key; the test lists its chat models.</summary>
public sealed class MistralProvider(HttpClient http) : OpenAiCompatibleProvider(http, CloudTimeout)
{
    internal static readonly TimeSpan CloudTimeout = TimeSpan.FromMinutes(2);

    public override AiProvider Kind => AiProvider.Mistral;

    protected override async Task<AiResult<AiConnectionInfo>> TestAsync(AiEndpoint endpoint, CancellationToken ct)
    {
        var (status, body) = await GetAsync(endpoint, "models", ct).ConfigureAwait(false);
        return status is >= 200 and <= 299
            ? AiResult<AiConnectionInfo>.Success(new AiConnectionInfo(AiModelLists.ParseMistral(body)))
            : AiResult<AiConnectionInfo>.Failure(AiProviderMessages.HttpError(endpoint, status, body));
    }
}

/// <summary>OpenRouter: a bearer key plus attribution headers. <c>/models</c> is public, so the key is checked against <c>/key</c> first.</summary>
public sealed class OpenRouterProvider(HttpClient http) : OpenAiCompatibleProvider(http, MistralProvider.CloudTimeout)
{
    public override AiProvider Kind => AiProvider.OpenRouter;

    protected override async Task<AiResult<AiConnectionInfo>> TestAsync(AiEndpoint endpoint, CancellationToken ct)
    {
        var (keyStatus, keyBody) = await GetAsync(endpoint, "key", ct).ConfigureAwait(false);
        if (keyStatus is < 200 or > 299) return AiResult<AiConnectionInfo>.Failure(AiProviderMessages.HttpError(endpoint, keyStatus, keyBody));
        var (status, body) = await GetAsync(endpoint, "models", ct).ConfigureAwait(false);
        if (status is < 200 or > 299)
            return AiResult<AiConnectionInfo>.Failure($"Your OpenRouter key works, but its model list didn't load (HTTP {status}). Try again.");
        var models = AiModelLists.ParseOpenRouter(body);
        if (models.Count == 0) return AiResult<AiConnectionInfo>.Failure("Your OpenRouter key works, but OpenRouter listed no models. Try again later.");
        return AiResult<AiConnectionInfo>.Success(new AiConnectionInfo(models.Select(m => m.Id).ToList(), models.Count(m => m.Free)));
    }
}

/// <summary>
/// A local OpenAI-compatible server (Ollama on port 11434, LM Studio on 1234): no key. It answers only once the
/// whole reply is written, and loading a model on a modest PC can take minutes, so the timeout is long.
/// </summary>
public sealed class LocalServerProvider(HttpClient http) : OpenAiCompatibleProvider(http, LocalTimeout)
{
    internal static readonly TimeSpan LocalTimeout = TimeSpan.FromMinutes(5);

    /// <summary>Where <see cref="DetectAsync"/> looks, in order.</summary>
    public static readonly IReadOnlyList<string> WellKnownUrls = [AiEndpoints.OllamaUrl, AiEndpoints.LmStudioUrl];

    public override AiProvider Kind => AiProvider.LocalServer;

    protected override async Task<AiResult<AiConnectionInfo>> TestAsync(AiEndpoint endpoint, CancellationToken ct)
    {
        var (status, body) = await GetAsync(endpoint, "models", ct).ConfigureAwait(false);
        if (status is < 200 or > 299) return AiResult<AiConnectionInfo>.Failure(AiProviderMessages.HttpError(endpoint, status, body));
        var models = AiModelLists.ParseLocalServer(body);
        if (models.Count == 0)
        {
            return AiResult<AiConnectionInfo>.Failure(AiEndpoints.LocalServerKindOf(endpoint.BaseUrl) switch
            {
                LocalServerKind.Ollama => "Ollama is running but has no models yet. Open a terminal and run `ollama pull llama3.2`, then test again.",
                LocalServerKind.LmStudio => "LM Studio's server is running but no model is downloaded. Download one in LM Studio, then test again.",
                _ => "The local AI server is running but lists no models. Add one, then test again.",
            });
        }
        return AiResult<AiConnectionInfo>.Success(new AiConnectionInfo(models));
    }

    /// <summary>
    /// Looks for Ollama, then LM Studio, on their usual localhost ports; the first that answers <c>/models</c>
    /// with at least one model wins. Null when neither runs.
    /// </summary>
    public async Task<LocalServerDetection?> DetectAsync(CancellationToken ct = default)
    {
        foreach (var url in WellKnownUrls)
        {
            var result = await TestConnectionAsync(url, ct).ConfigureAwait(false);
            if (result.IsSuccess) return new LocalServerDetection(url, AiEndpoints.LocalServerKindOf(url), result.Value!.Models);
        }
        return null;
    }
}

/// <summary>
/// Which characters an API key can have: visible ASCII, without the quote, comma and backslash that would break
/// (or be read as structure in) an Authorization header. A key outside that is a paste mistake, and is reported
/// with <see cref="Message"/> - never with the header parser's own words, which quote the key.
/// </summary>
public static class ApiKeyCharacters
{
    public const string Message = "That key has characters an API key can't have.";

    public static bool AreValid(string key) =>
        key.Length > 0 && key.All(c => c is > ' ' and <= '~' and not '"' and not ',' and not '\\');
}
