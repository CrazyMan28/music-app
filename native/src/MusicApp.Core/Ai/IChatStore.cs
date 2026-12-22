namespace MusicApp.Core.Ai;

/// <summary>A library-chat conversation (the <c>chat_sessions</c> table).</summary>
public sealed record ChatSession(long Id, string Title, DateTimeOffset CreatedAt, DateTimeOffset UpdatedAt);

/// <summary>One saved turn (the <c>chat_messages</c> table). <paramref name="Role"/> is user, assistant or tool.</summary>
/// <param name="ToolCallsJson">JSON array of tool_calls for assistant turns that invoked tools.</param>
public sealed record StoredChatMessage(
    long Id, long SessionId, string Role, string Content, string? ToolCallsJson, string? ToolCallId, string? ToolName, DateTimeOffset CreatedAt);

/// <summary>A song label/tag (the <c>labels</c> table).</summary>
public sealed record SongLabel(long Id, string Name);

/// <summary>
/// Library chat sessions and messages in the shared library file (ChatRepository.kt, ChatDao.kt). New rows have
/// no <c>syncId</c> (the sync engine assigns it). Thread-safe.
/// </summary>
public interface IChatStore
{
    /// <summary>Raised after a change, with the id of the session it touched (0: any, for chats that arrived by sync).</summary>
    event EventHandler<long>? Changed;

    /// <summary>Most recently updated first.</summary>
    Task<IReadOnlyList<ChatSession>> GetSessionsAsync(CancellationToken ct = default);
    Task<ChatSession?> FindSessionAsync(long id, CancellationToken ct = default);
    Task<long> CreateSessionAsync(string title = "New chat", CancellationToken ct = default);

    /// <summary>Trims the title; a blank one becomes "New chat".</summary>
    Task RenameSessionAsync(long id, string title, CancellationToken ct = default);
    Task DeleteSessionAsync(long id, CancellationToken ct = default);

    /// <summary>Adds a message and moves the session's <c>updatedAt</c> to now. Returns the message id.</summary>
    Task<long> AppendMessageAsync(long sessionId, string role, string content, string? toolCallsJson = null,
        string? toolCallId = null, string? toolName = null, CancellationToken ct = default);
    Task DeleteMessageAsync(long id, CancellationToken ct = default);

    /// <summary>Drops a failed/incomplete turn starting at <paramref name="fromMessageId"/> (inclusive).</summary>
    Task DeleteFromMessageAsync(long sessionId, long fromMessageId, CancellationToken ct = default);

    /// <summary>Oldest first (by createdAt, then id).</summary>
    Task<IReadOnlyList<StoredChatMessage>> GetMessagesAsync(long sessionId, CancellationToken ct = default);

    /// <summary>Titles a session still called "New chat" after its first user message (first 48 characters, one line).</summary>
    Task MaybeAutoTitleAsync(long sessionId, string firstUserText, CancellationToken ct = default);
}

/// <summary>Song labels in the shared library file (LabelRepository.kt). Names match case-insensitively.</summary>
public interface ILabelStore
{
    /// <summary>Sorted by name, ignoring case.</summary>
    Task<IReadOnlyList<SongLabel>> GetLabelsAsync(CancellationToken ct = default);

    /// <summary>Labels the song (creating the label if needed). Throws <see cref="InvalidOperationException"/> "Song N not found." for an unknown song.</summary>
    Task<SongLabel> AddLabelToSongAsync(long songId, string labelName, CancellationToken ct = default);

    /// <summary>False when no such label exists.</summary>
    Task<bool> RemoveLabelFromSongAsync(long songId, string labelName, CancellationToken ct = default);
    Task<IReadOnlyList<long>> SongIdsWithLabelAsync(string labelName, CancellationToken ct = default);
}
