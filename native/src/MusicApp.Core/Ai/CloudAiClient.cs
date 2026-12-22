using MusicApp.Core.Settings;

namespace MusicApp.Core.Ai;

/// <summary>The cloud (or local-server) side of the AI features, whichever provider Settings selects.</summary>
public interface ICloudAi
{
    Task<AiResult<SongQuery>> ResolveSongQueryAsync(string userText, CancellationToken ct = default);
    Task<AiResult<AiRecommendations>> RecommendSongsAsync(string userText, CancellationToken ct = default);
    Task<AiResult<ChatMessage>> ChatAsync(IReadOnlyList<ChatMessage> messages, IReadOnlyList<ChatTool>? tools, CancellationToken ct = default);
    Task<AiResult<AiConnectionInfo>> TestConnectionAsync(AiProvider provider, string keyOrUrl, CancellationToken ct = default);
    Task<LocalServerDetection?> DetectLocalServerAsync(CancellationToken ct = default);
}

public sealed class CloudAiClient : ICloudAi, IDisposable
{
    public CloudAiClient(ISettingsStore settings, ISecretStore secrets, HttpMessageHandler? handler = null) { }

    public Task<AiResult<SongQuery>> ResolveSongQueryAsync(string userText, CancellationToken ct = default) => throw new NotImplementedException();
    public Task<AiResult<AiRecommendations>> RecommendSongsAsync(string userText, CancellationToken ct = default) => throw new NotImplementedException();
    public Task<AiResult<ChatMessage>> ChatAsync(IReadOnlyList<ChatMessage> messages, IReadOnlyList<ChatTool>? tools, CancellationToken ct = default) => throw new NotImplementedException();
    public Task<AiResult<AiConnectionInfo>> TestConnectionAsync(AiProvider provider, string keyOrUrl, CancellationToken ct = default) => throw new NotImplementedException();
    public Task<LocalServerDetection?> DetectLocalServerAsync(CancellationToken ct = default) => throw new NotImplementedException();
    public void Dispose() { }
}
