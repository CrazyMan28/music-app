using MusicApp.Core.Online;
using MusicApp.Core.Settings;

namespace MusicApp.Core.Ai;

/// <summary>The on-device model the AI uses (the models folder); <see cref="Changed"/> when it may have changed.</summary>
public interface IActiveModelSource
{
    InstalledModel? ActiveModel { get; }
    event EventHandler? Changed;
}

public enum AiReadinessKind { Ready, MissingKey, MissingModel }

/// <summary>Whether the AI can answer right now, and if not, what the user needs to set up (SongAi.kt AiReadiness).</summary>
/// <param name="Provider">The cloud provider, for <see cref="AiEngine.Cloud"/> (ready or missing its key/model/server).</param>
/// <param name="ModelName">The on-device model's name when ready on device.</param>
public sealed record AiReadiness(AiReadinessKind Kind, AiEngine Engine, AiProvider? Provider, string? ModelName)
{
    public bool IsReady => Kind == AiReadinessKind.Ready;

    public static AiReadiness Ready(AiEngine engine, string? modelName, AiProvider? provider = null) => new(AiReadinessKind.Ready, engine, provider, modelName);
    public static AiReadiness MissingKey(AiProvider provider) => new(AiReadinessKind.MissingKey, AiEngine.Cloud, provider, null);
    public static AiReadiness MissingModel { get; } = new(AiReadinessKind.MissingModel, AiEngine.OnDevice, null, null);
}

/// <summary>"Name that song": what the AI understood, and the videos found for it (best first).</summary>
public sealed record NameThatSongResult(SongQuery Query, IReadOnlyList<SearchResult> Candidates);

public interface IAiAssistant
{
    AiReadiness Readiness();
    AiReadiness ChatReadiness();
    event EventHandler? ReadinessChanged;
    void SelectCloud(AiProvider provider);
    void SelectOnDevice();
    void UseOnDeviceModel(string modelId);
    void SetApiKey(AiProvider provider, string? key);
    Task<AiResult<SongQuery>> ResolveSongQueryAsync(string userText, CancellationToken ct = default);
    Task<AiResult<AiRecommendations>> RecommendSongsAsync(string userText, CancellationToken ct = default);
    Task<AiResult<IReadOnlyList<SearchResult>>> FindCandidatesAsync(SongQuery query, int maxResults = AiAssistant.MaxCandidates, CancellationToken ct = default);
    Task<AiResult<NameThatSongResult>> NameThatSongAsync(string description, CancellationToken ct = default);
    Task<SearchResult?> FindMatchAsync(SongRecommendation recommendation, CancellationToken ct = default);
    Task<IReadOnlyDictionary<string, SearchResult?>> FindMatchesAsync(IReadOnlyList<SongRecommendation> recommendations, CancellationToken ct = default);
}

/// <summary>
/// The AI features' one entry point (SongAi.kt): routes "Name that song" and Discover to the selected cloud provider
/// (Mistral, OpenRouter or a local server) or to the on-device model, per <see cref="AppSettings.AiEngine"/>; all speak
/// the same JSON, parsed by the same code. Also does the lookups the AI screen needs (AskViewModel.kt): candidates
/// for a guess, and the best video for each Discover suggestion. Library chat needs tool calling, so its readiness
/// (<see cref="ChatReadiness"/>) is always the cloud provider's.
/// </summary>
public sealed class AiAssistant : IAiAssistant, IDisposable
{
    public const int MaxCandidates = 20;

    /// <summary>Discover lookups run a few at a time (AskViewModel.LOOKUP_CONCURRENCY).</summary>
    public const int LookupConcurrency = 3;

    private readonly ISettingsStore _settings;
    private readonly ISecretStore _secrets;
    private readonly ICloudAi _cloud;
    private readonly IOnDeviceAi _onDevice;
    private readonly IActiveModelSource _models;
    private readonly IMusicSearch _search;

    public AiAssistant(ISettingsStore settings, ISecretStore secrets, ICloudAi cloud, IOnDeviceAi onDevice, IActiveModelSource models, IMusicSearch search)
    {
        _settings = settings;
        _secrets = secrets;
        _cloud = cloud;
        _onDevice = onDevice;
        _models = models;
        _search = search;
        _settings.Changed += OnSettingsChanged;
        _models.Changed += OnModelsChanged;
    }

    /// <summary>Raised (on any thread) when the engine, provider, a setting or the models may have changed. Keys aren't observable: re-check after saving one.</summary>
    public event EventHandler? ReadinessChanged;

    public AiReadiness Readiness() => _settings.Current.AiEngine switch
    {
        AiEngine.OnDevice => _models.ActiveModel is { } model ? AiReadiness.Ready(AiEngine.OnDevice, model.Name) : AiReadiness.MissingModel,
        _ => CloudReadiness(_settings.Current.AiProvider),
    };

    /// <summary>Library chat's readiness: the cloud provider's, whatever the engine.</summary>
    public AiReadiness ChatReadiness() => CloudReadiness(_settings.Current.AiProvider);

    private AiReadiness CloudReadiness(AiProvider provider) =>
        AiEndpoints.Resolve(provider, _settings.Current, _secrets) is null
            ? AiReadiness.MissingKey(provider)
            : AiReadiness.Ready(AiEngine.Cloud, null, provider);

    public void SelectCloud(AiProvider provider) => _settings.Update(s => s with { AiEngine = AiEngine.Cloud, AiProvider = provider });

    public void SelectOnDevice() => _settings.Update(s => s with { AiEngine = AiEngine.OnDevice });

    /// <summary>"Use" on a model: it becomes the active one and the AI runs on this computer (ModelsViewModel.use).</summary>
    public void UseOnDeviceModel(string modelId) => _settings.Update(s => s with { ActiveLocalModel = modelId, AiEngine = AiEngine.OnDevice });

    /// <summary>Saves (or with a blank value, removes) a provider's key in the secret store. The local server has none.</summary>
    public void SetApiKey(AiProvider provider, string? key)
    {
        if (AiSecretNames.For(provider) is not { } name) throw new ArgumentException($"{provider.Label()} doesn't use an API key.", nameof(provider));
        var clean = string.IsNullOrWhiteSpace(key) ? null : key.Trim();
        // A key travels in an HTTP header: spaces, commas and control characters would break (or split) it.
        if (clean is not null && clean.Any(c => char.IsControl(c) || char.IsWhiteSpace(c) || c == ','))
        {
            throw new ArgumentException("That key has spaces, commas or line breaks in it. Copy it again from the provider's site.", nameof(key));
        }
        _secrets.Set(name, clean);
        ReadinessChanged?.Invoke(this, EventArgs.Empty);
    }

    public Task<AiResult<SongQuery>> ResolveSongQueryAsync(string userText, CancellationToken ct = default) =>
        _settings.Current.AiEngine == AiEngine.OnDevice
            ? RunLocalAsync(AiPrompts.SongQuery.Trim(), userText, SongQueryParser.Parse, ct)
            : _cloud.ResolveSongQueryAsync(userText, ct);

    public Task<AiResult<AiRecommendations>> RecommendSongsAsync(string userText, CancellationToken ct = default) =>
        _settings.Current.AiEngine == AiEngine.OnDevice
            ? RunLocalAsync(AiPrompts.LocalDiscovery, userText, RecommendationParser.Parse, ct)
            : _cloud.RecommendSongsAsync(userText, ct);

    private async Task<AiResult<T>> RunLocalAsync<T>(string system, string user, Func<string, T?> parse, CancellationToken ct) where T : class
    {
        if (_models.ActiveModel is not { } model) return AiResult<T>.Failure("Download an on-device model first (Settings › On-device models).");
        string raw;
        try
        {
            raw = await _onDevice.GenerateAsync(model, system, user, ct).ConfigureAwait(false);
        }
        catch (OperationCanceledException)
        {
            throw;
        }
        catch (LocalLlmException e)
        {
            return AiResult<T>.Failure(string.IsNullOrEmpty(e.Message) ? "On-device model failed." : e.Message);
        }
        catch (Exception e)
        {
            // Engines throw LocalLlmException, but anything unexpected must still reach the screen as words.
            return AiResult<T>.Failure($"{model.Name} couldn't run: {(string.IsNullOrEmpty(e.Message) ? e.GetType().Name : e.Message)}");
        }
        if (string.IsNullOrWhiteSpace(raw)) return AiResult<T>.Failure($"{model.Name} returned no answer. Try again, or try a bigger model.");
        return parse(raw) is { } parsed
            ? AiResult<T>.Success(parsed)
            : AiResult<T>.Failure($"{model.Name} gave an answer the app couldn't read. Try again or rephrase - bigger models are more reliable.");
    }

    /// <summary>
    /// Videos for <paramref name="query"/>, best first (SongSearchRepositoryImpl.search): its search query, then the
    /// fallbacks until one finds something, ranked against the guessed title and artist. Empty when nothing matched.
    /// </summary>
    public async Task<AiResult<IReadOnlyList<SearchResult>>> FindCandidatesAsync(SongQuery query, int maxResults = MaxCandidates, CancellationToken ct = default)
    {
        foreach (var text in new[] { query.SearchQuery }.Concat(query.FallbackQueries()))
        {
            if (string.IsNullOrWhiteSpace(text)) continue;
            IReadOnlyList<SearchResult> found;
            try
            {
                found = await _search.SearchAsync(text, ct).ConfigureAwait(false);
            }
            catch (Exception e) when (e is not OperationCanceledException || !ct.IsCancellationRequested)
            {
                return AiResult<IReadOnlyList<SearchResult>>.Failure($"Search failed: {e.Message}");
            }
            if (found.Count == 0) continue;
            var byId = found.GroupBy(r => r.VideoId).ToDictionary(g => g.Key, g => g.First());
            var ranked = CandidateRanker.Rank(found.Select(r => new YouTubeVideo(r.VideoId, r.Title, r.Artist, r.Duration, r.ThumbnailUrl)).ToList(), query.Title, query.Artist);
            return AiResult<IReadOnlyList<SearchResult>>.Success(ranked.Select(v => byId[v.Id]).Take(Math.Max(1, maxResults)).ToList());
        }
        return AiResult<IReadOnlyList<SearchResult>>.Success([]);
    }

    /// <summary>"Name that song": the description to a guess, then the videos for it.</summary>
    public async Task<AiResult<NameThatSongResult>> NameThatSongAsync(string description, CancellationToken ct = default)
    {
        var text = description.Trim();
        if (text.Length == 0) return AiResult<NameThatSongResult>.Failure("Message is empty.");
        var guess = await ResolveSongQueryAsync(text, ct).ConfigureAwait(false);
        if (!guess.IsSuccess) return AiResult<NameThatSongResult>.Failure(guess.Error!);
        var candidates = await FindCandidatesAsync(guess.Value!, MaxCandidates, ct).ConfigureAwait(false);
        return candidates.IsSuccess
            ? AiResult<NameThatSongResult>.Success(new NameThatSongResult(guess.Value!, candidates.Value!))
            : AiResult<NameThatSongResult>.Failure(candidates.Error!);
    }

    /// <summary>The best video for one Discover suggestion; null when nothing was found or the search failed.</summary>
    public async Task<SearchResult?> FindMatchAsync(SongRecommendation recommendation, CancellationToken ct = default)
    {
        var result = await FindCandidatesAsync(recommendation.ToSongQuery(), 1, ct).ConfigureAwait(false);
        return result.IsSuccess ? result.Value!.FirstOrDefault() : null;
    }

    /// <summary>Best videos for every suggestion, by <see cref="SongRecommendation.Key"/>, <see cref="LookupConcurrency"/> at a time.</summary>
    public async Task<IReadOnlyDictionary<string, SearchResult?>> FindMatchesAsync(IReadOnlyList<SongRecommendation> recommendations, CancellationToken ct = default)
    {
        using var permits = new SemaphoreSlim(LookupConcurrency);
        var lookups = recommendations.DistinctBy(r => r.Key).Select(async rec =>
        {
            await permits.WaitAsync(ct).ConfigureAwait(false);
            try
            {
                return (rec.Key, Match: await FindMatchAsync(rec, ct).ConfigureAwait(false));
            }
            finally
            {
                permits.Release();
            }
        }).ToList();
        var done = await Task.WhenAll(lookups).ConfigureAwait(false);
        return done.ToDictionary(d => d.Key, d => d.Match);
    }

    private void OnSettingsChanged(object? sender, AppSettings e) => ReadinessChanged?.Invoke(this, EventArgs.Empty);

    private void OnModelsChanged(object? sender, EventArgs e) => ReadinessChanged?.Invoke(this, EventArgs.Empty);

    public void Dispose()
    {
        _settings.Changed -= OnSettingsChanged;
        _models.Changed -= OnModelsChanged;
    }
}
