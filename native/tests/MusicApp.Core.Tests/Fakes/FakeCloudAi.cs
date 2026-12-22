using MusicApp.Core.Ai;

namespace MusicApp.Core.Tests.Fakes;

/// <summary>An AI that answers from scripts and records every chat request it got.</summary>
public sealed class FakeCloudAi : ICloudAi
{
    public Queue<AiResult<ChatMessage>> ChatReplies { get; } = new();
    public List<IReadOnlyList<ChatMessage>> ChatRequests { get; } = [];
    public List<IReadOnlyList<ChatTool>?> ChatTools { get; } = [];
    public Func<string, AiResult<SongQuery>> SongQuery { get; set; } = _ => AiResult<SongQuery>.Failure("not scripted");
    public Func<string, AiResult<AiRecommendations>> Recommend { get; set; } = _ => AiResult<AiRecommendations>.Failure("not scripted");
    /// <summary>When set, the chat request with this 1-based number (and later ones) never answers; only cancellation ends it.</summary>
    public int? HangFromCall { get; set; }
    /// <summary>When set, the chat request with this 1-based number throws <see cref="ThrowWith"/> instead of answering.</summary>
    public int? ThrowOnCall { get; set; }
    public Exception ThrowWith { get; set; } = new InvalidOperationException("boom");

    public Task<AiResult<SongQuery>> ResolveSongQueryAsync(string userText, CancellationToken ct = default) => Task.FromResult(SongQuery(userText));
    public Task<AiResult<AiRecommendations>> RecommendSongsAsync(string userText, CancellationToken ct = default) => Task.FromResult(Recommend(userText));

    public async Task<AiResult<ChatMessage>> ChatAsync(IReadOnlyList<ChatMessage> messages, IReadOnlyList<ChatTool>? tools, CancellationToken ct = default)
    {
        ChatRequests.Add(messages.ToList());
        ChatTools.Add(tools);
        if (ChatRequests.Count >= HangFromCall) await Task.Delay(Timeout.Infinite, ct);
        if (ChatRequests.Count == ThrowOnCall) throw ThrowWith;
        return ChatReplies.Count > 0 ? ChatReplies.Dequeue() : AiResult<ChatMessage>.Failure("no reply scripted");
    }

    public Task<AiResult<AiConnectionInfo>> TestConnectionAsync(AiProvider provider, string keyOrUrl, CancellationToken ct = default) =>
        Task.FromResult(AiResult<AiConnectionInfo>.Failure("not scripted"));

    public Task<LocalServerDetection?> DetectLocalServerAsync(CancellationToken ct = default) => Task.FromResult<LocalServerDetection?>(null);

    public static AiResult<ChatMessage> Text(string text) => AiResult<ChatMessage>.Success(new ChatMessage("assistant", text));

    public static AiResult<ChatMessage> Calls(params (string Id, string Name, string Args)[] calls) =>
        AiResult<ChatMessage>.Success(new ChatMessage("assistant", "", calls.Select(c => new ToolCall(c.Id, "function", new ToolFunctionCall(c.Name, c.Args))).ToList()));
}
