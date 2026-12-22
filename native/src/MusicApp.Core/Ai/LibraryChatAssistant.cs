using System.Text.Json;
using MusicApp.Core.Library;

namespace MusicApp.Core.Ai;

public enum PendingLibraryAction { DeleteSong, DeletePlaylist }

/// <summary>A delete the model asked for; it only happens when the user confirms (<see cref="LibraryChatAssistant.ConfirmPendingAsync"/>).</summary>
/// <param name="Label">What is being deleted, for the confirm dialog ("Title · Artist", or the playlist name).</param>
public sealed record PendingLibraryConfirm(PendingLibraryAction Action, long TargetId, string Label);

/// <param name="ToolNames">The tools that ran during the turn, in order.</param>
/// <param name="PendingConfirm">A delete waiting for the user's Confirm tap, if the model asked for one.</param>
public sealed record ChatTurnResult(string AssistantText, IReadOnlyList<string> ToolNames, PendingLibraryConfirm? PendingConfirm);

public enum VisibleChatKind { User, Assistant, ToolActivity }

/// <summary>A chat bubble. <paramref name="UsedTools"/>: an assistant answer that came with tool calls.</summary>
public sealed record VisibleChatMessage(long Id, VisibleChatKind Kind, string Text, bool UsedTools);

/// <summary>
/// Multi-turn library chat (LibraryChatAssistant.kt): every turn is saved in the chat tables, the selected provider
/// is called with the library tools, tools run, and the loop continues until the model answers in words (at most
/// <see cref="MaxToolRounds"/> rounds). Library chat needs tool calling, so it always uses the cloud provider
/// (Mistral, OpenRouter or the local server), whatever the AI engine is set to.
/// </summary>
public sealed class LibraryChatAssistant(ICloudAi ai, IChatStore chats, LibraryChatToolExecutor tools, ILibraryStore library)
{
    public const int MaxToolRounds = 8;

    /// <summary>Longest message the chat box takes (AiChatViewModel.MAX_INPUT).</summary>
    public const int MaxInput = 2000;

    private static readonly JsonSerializerOptions Json = OpenAiCompatibleProvider.Json;

    /// <summary>
    /// Sends <paramref name="userText"/> in <paramref name="sessionId"/>. When the first request fails the user's
    /// message is taken back out (so a retry doesn't duplicate it) and the error returned; a failure later in the
    /// tool loop closes the turn with "Something went wrong: ..." so the saved history stays valid for the API.
    /// Cancelling drops the unfinished turn and throws <see cref="OperationCanceledException"/>.
    /// </summary>
    public async Task<AiResult<ChatTurnResult>> SendUserMessageAsync(long sessionId, string userText, CancellationToken ct = default)
    {
        var trimmed = userText.Trim();
        if (trimmed.Length == 0) return AiResult<ChatTurnResult>.Failure("Message is empty.");

        var userMessageId = await chats.AppendMessageAsync(sessionId, "user", trimmed, ct: ct).ConfigureAwait(false);
        try
        {
            await chats.MaybeAutoTitleAsync(sessionId, trimmed, ct).ConfigureAwait(false);
            var history = await chats.GetMessagesAsync(sessionId, ct).ConfigureAwait(false);
            var messages = new List<ChatMessage> { new("system", LibraryChatTools.SystemPrompt) };
            messages.AddRange(ToApiMessages(history));

            var usedTools = new List<string>();
            var wroteAssistantOrTool = false;
            PendingLibraryConfirm? pending = null;

            for (var round = 0; round < MaxToolRounds; round++)
            {
                var result = await ai.ChatAsync(messages, LibraryChatTools.Definitions, ct).ConfigureAwait(false);
                if (!result.IsSuccess)
                {
                    if (!wroteAssistantOrTool)
                    {
                        await chats.DeleteMessageAsync(userMessageId, CancellationToken.None).ConfigureAwait(false);
                        return AiResult<ChatTurnResult>.Failure(result.Error!);
                    }
                    var text = $"Something went wrong: {result.Error}";
                    await chats.AppendMessageAsync(sessionId, "assistant", text, ct: CancellationToken.None).ConfigureAwait(false);
                    return AiResult<ChatTurnResult>.Success(new ChatTurnResult(text, usedTools, pending));
                }

                var reply = result.Value!;
                var calls = reply.ToolCalls ?? [];
                if (calls.Count == 0)
                {
                    var text = reply.Content?.Trim() is { Length: > 0 } t ? t : "Done.";
                    await chats.AppendMessageAsync(sessionId, "assistant", text, ct: CancellationToken.None).ConfigureAwait(false);
                    return AiResult<ChatTurnResult>.Success(new ChatTurnResult(text, usedTools, pending));
                }

                await chats.AppendMessageAsync(sessionId, "assistant", reply.Content ?? "",
                    toolCallsJson: JsonSerializer.Serialize(calls, Json), ct: ct).ConfigureAwait(false);
                wroteAssistantOrTool = true;
                messages.Add(new ChatMessage("assistant", reply.Content, calls));

                foreach (var call in calls)
                {
                    usedTools.Add(call.Function.Name);
                    var toolResult = await tools.ExecuteAsync(call.Function.Name, call.Function.Arguments, ct).ConfigureAwait(false);
                    pending = ParsePendingConfirm(toolResult) ?? pending;
                    await chats.AppendMessageAsync(sessionId, "tool", toolResult, toolCallId: call.Id, toolName: call.Function.Name, ct: ct).ConfigureAwait(false);
                    messages.Add(new ChatMessage("tool", toolResult, ToolCallId: call.Id, Name: call.Function.Name));
                }
            }

            const string fallback = "I hit the tool-call limit. Tell me what to do next.";
            await chats.AppendMessageAsync(sessionId, "assistant", fallback, ct: CancellationToken.None).ConfigureAwait(false);
            return AiResult<ChatTurnResult>.Success(new ChatTurnResult(fallback, usedTools, pending));
        }
        catch (OperationCanceledException) when (ct.IsCancellationRequested)
        {
            // An unfinished turn (maybe an assistant tool call without its results) would break the next request.
            await chats.DeleteFromMessageAsync(sessionId, userMessageId, CancellationToken.None).ConfigureAwait(false);
            throw;
        }
    }

    /// <summary>
    /// The user tapped Confirm: the only path that actually deletes (AiChatViewModel.confirmPendingDelete). A song
    /// is removed with its file. The outcome is saved as an assistant message and returned.
    /// </summary>
    public async Task<AiResult<string>> ConfirmPendingAsync(long sessionId, PendingLibraryConfirm pending, CancellationToken ct = default)
    {
        string summary;
        try
        {
            if (pending.Action == PendingLibraryAction.DeleteSong)
            {
                var song = (await library.GetSongsAsync(ct).ConfigureAwait(false)).FirstOrDefault(s => s.Id == pending.TargetId);
                if (song is null) return AiResult<string>.Failure("Song not found.");
                await library.DeleteSongAsync(song.Id, deleteFile: true, ct).ConfigureAwait(false);
                summary = $"Deleted “{song.Title}” from this device.";
            }
            else
            {
                await library.DeletePlaylistAsync(pending.TargetId, ct).ConfigureAwait(false);
                summary = $"Deleted playlist “{pending.Label}”.";
            }
        }
        catch (Exception e) when (e is not OperationCanceledException)
        {
            return AiResult<string>.Failure(string.IsNullOrEmpty(e.Message) ? "Couldn't delete." : e.Message);
        }
        await chats.AppendMessageAsync(sessionId, "assistant", summary, ct: CancellationToken.None).ConfigureAwait(false);
        return AiResult<string>.Success(summary);
    }

    /// <summary>What the chat screen shows for the saved turns (AiChatViewModel.visibleMessages).</summary>
    public static IReadOnlyList<VisibleChatMessage> Visible(IReadOnlyList<StoredChatMessage> messages)
    {
        var visible = new List<VisibleChatMessage>(messages.Count);
        foreach (var m in messages)
        {
            switch (m.Role)
            {
                case "user":
                    visible.Add(new VisibleChatMessage(m.Id, VisibleChatKind.User, m.Content, false));
                    break;
                case "assistant":
                    var text = m.Content.Trim();
                    var usedTools = m.ToolCallsJson is not null;
                    if (text.Length > 0) visible.Add(new VisibleChatMessage(m.Id, VisibleChatKind.Assistant, text, usedTools));
                    else if (usedTools) visible.Add(new VisibleChatMessage(m.Id, VisibleChatKind.ToolActivity, "Working with your library…", false));
                    break;
                case "tool":
                    var name = m.ToolName?.Replace('_', ' ') ?? "";
                    if (name.Length > 0) visible.Add(new VisibleChatMessage(m.Id, VisibleChatKind.ToolActivity, char.ToUpperInvariant(name[0]) + name[1..], false));
                    break;
            }
        }
        return visible;
    }

    private static PendingLibraryConfirm? ParsePendingConfirm(string toolResult)
    {
        if (LenientJson.ParseObject(toolResult) is not { } obj) return null;
        if (obj.String("needs_user_confirm") != "true") return null;
        if (obj.String("action") is not { } action || obj.String("label") is not { } label) return null;
        if (!long.TryParse(obj.String("target_id"), out var id)) return null;
        return action switch
        {
            "delete_song" => new PendingLibraryConfirm(PendingLibraryAction.DeleteSong, id, label),
            "delete_playlist" => new PendingLibraryConfirm(PendingLibraryAction.DeletePlaylist, id, label),
            _ => null,
        };
    }

    private static IEnumerable<ChatMessage> ToApiMessages(IEnumerable<StoredChatMessage> history)
    {
        foreach (var m in history)
        {
            switch (m.Role)
            {
                case "user":
                    yield return new ChatMessage("user", m.Content);
                    break;
                case "assistant":
                    yield return new ChatMessage("assistant", string.IsNullOrWhiteSpace(m.Content) ? null : m.Content, DecodeToolCalls(m.ToolCallsJson));
                    break;
                case "tool":
                    yield return new ChatMessage("tool", m.Content, ToolCallId: m.ToolCallId, Name: m.ToolName);
                    break;
            }
        }
    }

    private static List<ToolCall>? DecodeToolCalls(string? json)
    {
        if (json is null) return null;
        try
        {
            return JsonSerializer.Deserialize<List<ToolCall>>(json, Json);
        }
        catch (JsonException)
        {
            return null;
        }
    }
}
