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

public sealed class AiAssistant(ISettingsStore settings, ISecretStore secrets, ICloudAi cloud, IOnDeviceAi onDevice, IActiveModelSource models, IMusicSearch search) : IAiAssistant
{
    public const int MaxCandidates = 20;
    public AiReadiness Readiness() => throw new NotImplementedException();
    public AiReadiness ChatReadiness() => throw new NotImplementedException();
    public event EventHandler? ReadinessChanged;
    public void SelectCloud(AiProvider provider) => throw new NotImplementedException();
    public void SelectOnDevice() => throw new NotImplementedException();
    public void UseOnDeviceModel(string modelId) => throw new NotImplementedException();
    public void SetApiKey(AiProvider provider, string? key) => throw new NotImplementedException();
    public Task<AiResult<SongQuery>> ResolveSongQueryAsync(string userText, CancellationToken ct = default) => throw new NotImplementedException();
    public Task<AiResult<AiRecommendations>> RecommendSongsAsync(string userText, CancellationToken ct = default) => throw new NotImplementedException();
    public Task<AiResult<IReadOnlyList<SearchResult>>> FindCandidatesAsync(SongQuery query, int maxResults = MaxCandidates, CancellationToken ct = default) => throw new NotImplementedException();
    public Task<AiResult<NameThatSongResult>> NameThatSongAsync(string description, CancellationToken ct = default) => throw new NotImplementedException();
    public Task<SearchResult?> FindMatchAsync(SongRecommendation recommendation, CancellationToken ct = default) => throw new NotImplementedException();
    public Task<IReadOnlyDictionary<string, SearchResult?>> FindMatchesAsync(IReadOnlyList<SongRecommendation> recommendations, CancellationToken ct = default) => throw new NotImplementedException();
    internal object Unused => (settings, secrets, cloud, onDevice, models, search, ReadinessChanged);
}
