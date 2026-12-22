using MusicApp.Core.Ai;
using MusicApp.Core.Library;
using MusicApp.Core.Tests.Fakes;
using MusicApp.Core.Tests.Support;

namespace MusicApp.Core.Tests.Ai;

// LibraryChatAssistant.kt and AiChatViewModel.kt (confirm, visible messages).
public sealed class LibraryChatAssistantTests : IDisposable
{
    private readonly TempDir _dir = new();
    private readonly SqliteLibraryStore _library;
    private readonly SqliteChatStore _chats;
    private readonly FakeCloudAi _ai = new();
    private readonly LibraryChatAssistant _assistant;

    public LibraryChatAssistantTests()
    {
        _library = SqliteLibraryStore.Open(_dir.File("music-app.db"));
        _chats = SqliteChatStore.Open(_dir.File("music-app.db"));
        _assistant = new LibraryChatAssistant(_ai, _chats, new LibraryChatToolExecutor(_library, _chats, new FakeMusicSearch(), new FakeDownloads()), _library);
    }

    public void Dispose()
    {
        _chats.Dispose();
        _library.Dispose();
        _dir.Dispose();
    }

    [Fact]
    public async Task An_empty_message_is_refused_without_calling_the_ai()
    {
        var s = await _chats.CreateSessionAsync();
        Assert.Equal("Message is empty.", (await _assistant.SendUserMessageAsync(s, "   ")).Error);
        Assert.Empty(_ai.ChatRequests);
    }

    [Fact]
    public async Task A_plain_answer_is_saved_after_the_user_message_and_titles_the_chat()
    {
        var s = await _chats.CreateSessionAsync();
        _ai.ChatReplies.Enqueue(FakeCloudAi.Text("  Hi there!  "));

        var turn = await _assistant.SendUserMessageAsync(s, "  hello  ");

        Assert.Equal("Hi there!", turn.Value!.AssistantText);
        Assert.Empty(turn.Value.ToolNames);
        Assert.Equal([("user", "hello"), ("assistant", "Hi there!")], (await _chats.GetMessagesAsync(s)).Select(m => (m.Role, m.Content)));
        Assert.Equal("hello", (await _chats.FindSessionAsync(s))!.Title);
        var request = Assert.Single(_ai.ChatRequests);
        Assert.Equal(new ChatMessage("system", LibraryChatTools.SystemPrompt), request[0]);
        Assert.Equal(new ChatMessage("user", "hello"), request[1]);
        Assert.Same(LibraryChatTools.Definitions, _ai.ChatTools.Single());
    }

    [Fact]
    public async Task A_blank_answer_becomes_Done()
    {
        var s = await _chats.CreateSessionAsync();
        _ai.ChatReplies.Enqueue(FakeCloudAi.Text(" "));
        Assert.Equal("Done.", (await _assistant.SendUserMessageAsync(s, "x")).Value!.AssistantText);
    }

    [Fact]
    public async Task A_first_call_failure_drops_the_user_message_so_a_retry_does_not_duplicate_it()
    {
        var s = await _chats.CreateSessionAsync();
        _ai.ChatReplies.Enqueue(AiResult<ChatMessage>.Failure("Mistral rate limit reached - wait a moment and try again."));

        var turn = await _assistant.SendUserMessageAsync(s, "hello");

        Assert.Equal("Mistral rate limit reached - wait a moment and try again.", turn.Error);
        Assert.Empty(await _chats.GetMessagesAsync(s));
    }

    [Fact]
    public async Task Tool_calls_run_and_are_saved_until_the_model_answers()
    {
        await _library.AddSongAsync(new NewSong("Dancing Queen", "ABBA", "v1", "/m/v1.m4a", 1000, null));
        var s = await _chats.CreateSessionAsync();
        _ai.ChatReplies.Enqueue(FakeCloudAi.Calls(("c1", "search_library", """{"query":"abba"}"""), ("c2", "list_playlists", "{}")));
        _ai.ChatReplies.Enqueue(FakeCloudAi.Text("You have one ABBA song."));

        var turn = await _assistant.SendUserMessageAsync(s, "what abba do I have?");

        Assert.Equal("You have one ABBA song.", turn.Value!.AssistantText);
        Assert.Equal(["search_library", "list_playlists"], turn.Value.ToolNames);
        var stored = await _chats.GetMessagesAsync(s);
        Assert.Equal(["user", "assistant", "tool", "tool", "assistant"], stored.Select(m => m.Role));
        Assert.Equal("""[{"id":"c1","type":"function","function":{"name":"search_library","arguments":"{\"query\":\"abba\"}"}},{"id":"c2","type":"function","function":{"name":"list_playlists","arguments":"{}"}}]""",
            stored[1].ToolCallsJson);
        Assert.Equal(("c1", "search_library"), (stored[2].ToolCallId, stored[2].ToolName));
        Assert.Contains("Dancing Queen", stored[2].Content, StringComparison.Ordinal);

        var second = _ai.ChatRequests[1];
        Assert.Equal(["system", "user", "assistant", "tool", "tool"], second.Select(m => m.Role));
        Assert.Equal("c2", second[4].ToolCallId);
        Assert.Equal("list_playlists", second[4].Name);
        Assert.Equal(2, second[2].ToolCalls!.Count);
    }

    [Fact]
    public async Task A_failure_mid_tool_loop_closes_the_turn_with_a_message()
    {
        var s = await _chats.CreateSessionAsync();
        _ai.ChatReplies.Enqueue(FakeCloudAi.Calls(("c1", "list_labels", "{}")));
        _ai.ChatReplies.Enqueue(AiResult<ChatMessage>.Failure("boom"));

        var turn = await _assistant.SendUserMessageAsync(s, "x");

        Assert.Equal("Something went wrong: boom", turn.Value!.AssistantText);
        Assert.Equal("Something went wrong: boom", (await _chats.GetMessagesAsync(s))[^1].Content);
    }

    [Fact]
    public async Task The_tool_call_limit_ends_the_turn_after_eight_rounds()
    {
        var s = await _chats.CreateSessionAsync();
        for (var i = 0; i < 9; i++) _ai.ChatReplies.Enqueue(FakeCloudAi.Calls(($"c{i}", "list_labels", "{}")));

        var turn = await _assistant.SendUserMessageAsync(s, "loop");

        Assert.Equal("I hit the tool-call limit. Tell me what to do next.", turn.Value!.AssistantText);
        Assert.Equal(8, _ai.ChatRequests.Count);
    }

    [Fact]
    public async Task A_delete_request_comes_back_as_a_pending_confirm_and_only_the_confirm_deletes()
    {
        var song = await _library.AddSongAsync(new NewSong("Hello", "Adele", "v1", _dir.File("v1.m4a"), 1000, null));
        File.WriteAllText(song.LocalPath, "audio");
        var s = await _chats.CreateSessionAsync();
        _ai.ChatReplies.Enqueue(FakeCloudAi.Calls(("c1", "delete_song", $$"""{"song_id":{{song.Id}}}""")));
        _ai.ChatReplies.Enqueue(FakeCloudAi.Text("Tap Confirm to delete it."));

        var pending = (await _assistant.SendUserMessageAsync(s, "delete hello")).Value!.PendingConfirm!;

        Assert.Equal(new PendingLibraryConfirm(PendingLibraryAction.DeleteSong, song.Id, "Hello · Adele"), pending);
        Assert.Single(await _library.GetSongsAsync());

        var done = await _assistant.ConfirmPendingAsync(s, pending);
        Assert.Equal("Deleted “Hello” from this device.", done.Value);
        Assert.Empty(await _library.GetSongsAsync());
        Assert.False(File.Exists(song.LocalPath));
        Assert.Equal("Deleted “Hello” from this device.", (await _chats.GetMessagesAsync(s))[^1].Content);
    }

    [Fact]
    public async Task Confirming_a_playlist_delete_deletes_it()
    {
        var playlist = await _library.CreatePlaylistAsync("Old mix");
        var s = await _chats.CreateSessionAsync();
        var done = await _assistant.ConfirmPendingAsync(s, new PendingLibraryConfirm(PendingLibraryAction.DeletePlaylist, playlist.Id, "Old mix"));
        Assert.Equal("Deleted playlist “Old mix”.", done.Value);
        Assert.Empty(await _library.GetPlaylistsAsync());
        Assert.Equal("Song not found.", (await _assistant.ConfirmPendingAsync(s, new PendingLibraryConfirm(PendingLibraryAction.DeleteSong, 77, "x"))).Error);
    }

    [Fact]
    public async Task Earlier_turns_are_sent_back_in_the_api_shape()
    {
        var s = await _chats.CreateSessionAsync();
        await _chats.AppendMessageAsync(s, "user", "first");
        await _chats.AppendMessageAsync(s, "assistant", "", toolCallsJson: """[{"id":"c1","type":"function","function":{"name":"list_labels","arguments":"{}"}}]""");
        await _chats.AppendMessageAsync(s, "tool", "{}", toolCallId: "c1", toolName: "list_labels");
        await _chats.AppendMessageAsync(s, "assistant", "ok", toolCallsJson: "garbage");
        await _chats.AppendMessageAsync(s, "system", "ignored");
        _ai.ChatReplies.Enqueue(FakeCloudAi.Text("fine"));

        await _assistant.SendUserMessageAsync(s, "second");

        var sent = _ai.ChatRequests.Single();
        Assert.Equal(["system", "user", "assistant", "tool", "assistant", "user"], sent.Select(m => m.Role));
        Assert.Null(sent[2].Content);
        Assert.Equal("list_labels", sent[2].ToolCalls!.Single().Function.Name);
        Assert.Equal(new ChatMessage("tool", "{}", null, "c1", "list_labels"), sent[3]);
        Assert.Equal(new ChatMessage("assistant", "ok"), sent[4]);
    }

    [Fact]
    public async Task Cancelling_mid_turn_drops_the_unfinished_turn()
    {
        var s = await _chats.CreateSessionAsync();
        await _chats.AppendMessageAsync(s, "user", "earlier");
        _ai.ChatReplies.Enqueue(FakeCloudAi.Calls(("c1", "list_labels", "{}")));
        _ai.HangFromCall = 2;
        using var cts = new CancellationTokenSource();
        var pending = _assistant.SendUserMessageAsync(s, "new", cts.Token);
        while (_ai.ChatRequests.Count < 2) await Task.Delay(5);
        await cts.CancelAsync();

        await Assert.ThrowsAnyAsync<OperationCanceledException>(() => pending);
        Assert.Equal(["earlier"], (await _chats.GetMessagesAsync(s)).Select(m => m.Content));
    }

    [Fact]
    public void Visible_messages_hide_tool_plumbing_behind_short_labels()
    {
        var t = DateTimeOffset.UnixEpoch;
        var visible = LibraryChatAssistant.Visible([
            new StoredChatMessage(1, 1, "user", "hi", null, null, null, t),
            new StoredChatMessage(2, 1, "assistant", "", "[]", null, null, t),
            new StoredChatMessage(3, 1, "tool", "{}", null, "c1", "search_library", t),
            new StoredChatMessage(4, 1, "assistant", " Done ", "[]", null, null, t),
            new StoredChatMessage(5, 1, "assistant", "Plain", null, null, null, t),
            new StoredChatMessage(6, 1, "assistant", "  ", null, null, null, t),
        ]);

        Assert.Equal([
            new VisibleChatMessage(1, VisibleChatKind.User, "hi", false),
            new VisibleChatMessage(2, VisibleChatKind.ToolActivity, "Working with your library…", false),
            new VisibleChatMessage(3, VisibleChatKind.ToolActivity, "Search library", false),
            new VisibleChatMessage(4, VisibleChatKind.Assistant, "Done", true),
            new VisibleChatMessage(5, VisibleChatKind.Assistant, "Plain", false),
        ], visible);
    }
}
