namespace MusicApp.Core.Ai;

public sealed record ChatStoreOptions
{
    public Func<DateTimeOffset>? Clock { get; init; }
    /// <summary>Open read-only (the library was written by a newer app); every change throws <see cref="InvalidOperationException"/>.</summary>
    public bool ReadOnly { get; init; }
}

public sealed class SqliteChatStore : IChatStore, ILabelStore, IDisposable
{
    public static SqliteChatStore Open(string databaseFile, ChatStoreOptions? options = null) => new();

    public event EventHandler<long>? Changed { add { } remove { } }
    public Task<IReadOnlyList<ChatSession>> GetSessionsAsync(CancellationToken ct = default) => throw new NotImplementedException();
    public Task<ChatSession?> FindSessionAsync(long id, CancellationToken ct = default) => throw new NotImplementedException();
    public Task<long> CreateSessionAsync(string title = "New chat", CancellationToken ct = default) => throw new NotImplementedException();
    public Task RenameSessionAsync(long id, string title, CancellationToken ct = default) => throw new NotImplementedException();
    public Task DeleteSessionAsync(long id, CancellationToken ct = default) => throw new NotImplementedException();
    public Task<long> AppendMessageAsync(long sessionId, string role, string content, string? toolCallsJson = null, string? toolCallId = null, string? toolName = null, CancellationToken ct = default) => throw new NotImplementedException();
    public Task DeleteMessageAsync(long id, CancellationToken ct = default) => throw new NotImplementedException();
    public Task DeleteFromMessageAsync(long sessionId, long fromMessageId, CancellationToken ct = default) => throw new NotImplementedException();
    public Task<IReadOnlyList<StoredChatMessage>> GetMessagesAsync(long sessionId, CancellationToken ct = default) => throw new NotImplementedException();
    public Task MaybeAutoTitleAsync(long sessionId, string firstUserText, CancellationToken ct = default) => throw new NotImplementedException();
    public Task<IReadOnlyList<SongLabel>> GetLabelsAsync(CancellationToken ct = default) => throw new NotImplementedException();
    public Task<SongLabel> AddLabelToSongAsync(long songId, string labelName, CancellationToken ct = default) => throw new NotImplementedException();
    public Task<bool> RemoveLabelFromSongAsync(long songId, string labelName, CancellationToken ct = default) => throw new NotImplementedException();
    public Task<IReadOnlyList<long>> SongIdsWithLabelAsync(string labelName, CancellationToken ct = default) => throw new NotImplementedException();
    public void Dispose() { }
}
