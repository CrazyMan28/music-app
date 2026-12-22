#pragma warning disable CS9113 // stub
using MusicApp.Core.Library;

namespace MusicApp.Core.Ai;

public enum PendingLibraryAction { DeleteSong, DeletePlaylist }

/// <summary>A delete the model asked for; it only happens when the user confirms (<see cref="LibraryChatAssistant.ConfirmPendingAsync"/>).</summary>
public sealed record PendingLibraryConfirm(PendingLibraryAction Action, long TargetId, string Label);

/// <param name="ToolNames">The tools that ran during the turn, in order.</param>
public sealed record ChatTurnResult(string AssistantText, IReadOnlyList<string> ToolNames, PendingLibraryConfirm? PendingConfirm);

public enum VisibleChatKind { User, Assistant, ToolActivity }

/// <param name="UsedTools">An assistant answer that came with tool calls.</param>
public sealed record VisibleChatMessage(long Id, VisibleChatKind Kind, string Text, bool UsedTools);

public sealed class LibraryChatAssistant(ICloudAi ai, IChatStore chats, LibraryChatToolExecutor tools, ILibraryStore library)
{
    public Task<AiResult<ChatTurnResult>> SendUserMessageAsync(long sessionId, string userText, CancellationToken ct = default) => throw new NotImplementedException();
    public Task<AiResult<string>> ConfirmPendingAsync(long sessionId, PendingLibraryConfirm pending, CancellationToken ct = default) => throw new NotImplementedException();
    public static IReadOnlyList<VisibleChatMessage> Visible(IReadOnlyList<StoredChatMessage> messages) => throw new NotImplementedException();
}
