using MusicApp.Core.Settings;

namespace MusicApp.Core.Ai;

/// <summary>The provider side of the AI features, whichever provider Settings selects.</summary>
public interface ICloudAi
{
    /// <summary>"Name that song": free text to the most likely song.</summary>
    Task<AiResult<SongQuery>> ResolveSongQueryAsync(string userText, CancellationToken ct = default);

    /// <summary>Discover: a mood, activity or reference to suggested songs with reasons.</summary>
    Task<AiResult<AiRecommendations>> RecommendSongsAsync(string userText, CancellationToken ct = default);

    /// <summary>Multi-turn chat with optional tools; the reply may carry tool calls.</summary>
    Task<AiResult<ChatMessage>> ChatAsync(IReadOnlyList<ChatMessage> messages, IReadOnlyList<ChatTool>? tools, CancellationToken ct = default);

    /// <summary>Tests a value the user typed (maybe unsaved): an API key, or a server URL for the local server.</summary>
    Task<AiResult<AiConnectionInfo>> TestConnectionAsync(AiProvider provider, string keyOrUrl, CancellationToken ct = default);

    /// <summary>Finds Ollama or LM Studio running on this computer; null when neither answers.</summary>
    Task<LocalServerDetection?> DetectLocalServerAsync(CancellationToken ct = default);
}

/// <summary>
/// OpenAI-compatible chat client (MistralClientImpl.kt). Each call resolves the endpoint from the provider
/// selected in <see cref="AppSettings.AiProvider"/> and the key in <see cref="ISecretStore"/>, so switching
/// providers needs no restart. <paramref name="handler"/> replaces the network in tests; by default cloud
/// providers share one connection pool and the local server gets one that fails fast when nothing listens.
/// </summary>
public sealed class CloudAiClient : ICloudAi, IDisposable
{
    private readonly ISettingsStore _settings;
    private readonly ISecretStore _secrets;
    private readonly HttpClient _cloudHttp;
    private readonly HttpClient _localHttp;
    private readonly Dictionary<AiProvider, IAiProvider> _providers;

    public CloudAiClient(ISettingsStore settings, ISecretStore secrets, HttpMessageHandler? handler = null)
    {
        _settings = settings;
        _secrets = secrets;
        if (handler is not null)
        {
            _cloudHttp = new HttpClient(handler, disposeHandler: false) { Timeout = Timeout.InfiniteTimeSpan };
            _localHttp = _cloudHttp;
        }
        else
        {
            _cloudHttp = new HttpClient(new SocketsHttpHandler { PooledConnectionLifetime = TimeSpan.FromMinutes(5) }) { Timeout = Timeout.InfiniteTimeSpan };
            // Connecting fails fast: when nothing listens on the port the user should hear "start Ollama" at once.
            _localHttp = new HttpClient(new SocketsHttpHandler { ConnectTimeout = TimeSpan.FromSeconds(5), UseProxy = false }) { Timeout = Timeout.InfiniteTimeSpan };
        }
        LocalServer = new LocalServerProvider(_localHttp);
        _providers = new Dictionary<AiProvider, IAiProvider>
        {
            [AiProvider.Mistral] = new MistralProvider(_cloudHttp),
            [AiProvider.OpenRouter] = new OpenRouterProvider(_cloudHttp),
            [AiProvider.LocalServer] = LocalServer,
        };
    }

    public LocalServerProvider LocalServer { get; }

    public IAiProvider Provider(AiProvider kind) => _providers[kind];

    /// <summary>The selected provider's endpoint from saved settings, or null while it isn't set up.</summary>
    public AiEndpoint? CurrentEndpoint()
    {
        var settings = _settings.Current;
        return _providers[settings.AiProvider].ResolveEndpoint(settings, _secrets);
    }

    public async Task<AiResult<SongQuery>> ResolveSongQueryAsync(string userText, CancellationToken ct = default)
    {
        if (CurrentEndpoint() is not { } endpoint) return AiResult<SongQuery>.Failure(NotConfigured());
        var request = new ChatCompletionRequest(endpoint.Model,
            [new ChatMessage("system", AiPrompts.SongQuery), new ChatMessage("user", userText)],
            ResponseFormat: "json_object");
        var r = await _providers[endpoint.Provider].CompleteAsync(endpoint, request, ct).ConfigureAwait(false);
        if (r.Message is null) return AiResult<SongQuery>.Failure(r.Status == 429 ? RateLimitedWithSearchHint(endpoint) : r.Error!);
        if (r.Message.Content is not { } content) return AiResult<SongQuery>.Failure(AiProviderMessages.NoContent(endpoint.Provider));
        return SongQueryParser.Parse(content) is { } query
            ? AiResult<SongQuery>.Success(query)
            : AiResult<SongQuery>.Failure(AiProviderMessages.Unreadable(endpoint.Provider));
    }

    public async Task<AiResult<AiRecommendations>> RecommendSongsAsync(string userText, CancellationToken ct = default)
    {
        if (CurrentEndpoint() is not { } endpoint) return AiResult<AiRecommendations>.Failure(NotConfigured());
        var request = new ChatCompletionRequest(endpoint.Model,
            [new ChatMessage("system", AiPrompts.Discovery), new ChatMessage("user", userText)],
            Temperature: 0.7, ResponseFormat: "json_object");
        var r = await _providers[endpoint.Provider].CompleteAsync(endpoint, request, ct).ConfigureAwait(false);
        if (r.Message is null) return AiResult<AiRecommendations>.Failure(r.Error!);
        if (r.Message.Content is not { } content) return AiResult<AiRecommendations>.Failure(AiProviderMessages.NoContent(endpoint.Provider));
        return RecommendationParser.Parse(content) is { } recommendations
            ? AiResult<AiRecommendations>.Success(recommendations)
            : AiResult<AiRecommendations>.Failure(AiProviderMessages.Unreadable(endpoint.Provider));
    }

    public async Task<AiResult<ChatMessage>> ChatAsync(IReadOnlyList<ChatMessage> messages, IReadOnlyList<ChatTool>? tools, CancellationToken ct = default)
    {
        if (CurrentEndpoint() is not { } endpoint) return AiResult<ChatMessage>.Failure(NotConfigured());
        if (endpoint.Provider == AiProvider.Mistral) messages = MistralToolCallIds.Rewrite(messages);
        var request = new ChatCompletionRequest(endpoint.Model, messages, Temperature: 0.4,
            Tools: tools, ToolChoice: tools is { Count: > 0 } ? "auto" : null);
        var r = await _providers[endpoint.Provider].CompleteAsync(endpoint, request, ct).ConfigureAwait(false);
        return r.Message is { } message ? AiResult<ChatMessage>.Success(message) : AiResult<ChatMessage>.Failure(r.Error!);
    }

    public Task<AiResult<AiConnectionInfo>> TestConnectionAsync(AiProvider provider, string keyOrUrl, CancellationToken ct = default) =>
        _providers[provider].TestConnectionAsync(keyOrUrl, ct);

    public Task<LocalServerDetection?> DetectLocalServerAsync(CancellationToken ct = default) => LocalServer.DetectAsync(ct);

    private string NotConfigured() => AiProviderMessages.NotConfigured(_settings.Current.AiProvider);

    private static string RateLimitedWithSearchHint(AiEndpoint endpoint) => endpoint.Provider == AiProvider.Mistral
        ? "Mistral is rate-limiting your API key right now. Wait a bit and try again, " +
          "or use \"Just search directly instead\" below - it doesn't need Mistral at all."
        : AiProviderMessages.HttpError(endpoint, 429) + " Or use \"Just search directly instead\" below - it doesn't need AI at all.";

    public void Dispose()
    {
        _cloudHttp.Dispose();
        if (!ReferenceEquals(_localHttp, _cloudHttp)) _localHttp.Dispose();
    }
}

/// <summary>
/// Mistral accepts only tool-call ids of exactly 9 letters and digits; a history written with another provider
/// ("call_0", UUIDs) is rewritten so each id maps to the same new id in the assistant call and its tool reply.
/// </summary>
internal static partial class MistralToolCallIds
{
    public static IReadOnlyList<ChatMessage> Rewrite(IReadOnlyList<ChatMessage> messages)
    {
        var used = new HashSet<string>(messages.SelectMany(Ids).Where(IsValid), StringComparer.Ordinal);
        var map = new Dictionary<string, string>(StringComparer.Ordinal);
        string Map(string id)
        {
            if (IsValid(id)) return id;
            if (map.TryGetValue(id, out var mapped)) return mapped;
            for (var n = 0; ; n++)
            {
                var hash = Convert.ToHexStringLower(System.Security.Cryptography.SHA256.HashData(System.Text.Encoding.UTF8.GetBytes(n == 0 ? id : $"{id}#{n}")));
                var candidate = hash[..9];
                if (used.Add(candidate)) return map[id] = candidate;
            }
        }
        return messages.Select(m => m with
        {
            ToolCalls = m.ToolCalls?.Select(c => c with { Id = Map(c.Id) }).ToList(),
            ToolCallId = m.ToolCallId is { } id ? Map(id) : null,
        }).ToList();
    }

    private static IEnumerable<string> Ids(ChatMessage m) =>
        (m.ToolCalls?.Select(c => c.Id) ?? []).Concat(m.ToolCallId is { } id ? [id] : []);

    private static bool IsValid(string id) => ValidId().IsMatch(id);

    [System.Text.RegularExpressions.GeneratedRegex("^[A-Za-z0-9]{9}$")]
    private static partial System.Text.RegularExpressions.Regex ValidId();
}
