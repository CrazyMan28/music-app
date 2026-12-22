using System.Text.Json.Nodes;
using MusicApp.Core.Ai;
using MusicApp.Core.Library;
using MusicApp.Core.Tests.Fakes;
using MusicApp.Core.Tests.Support;

namespace MusicApp.Core.Tests.Ai;

// Review fixes 1, 5 and 11: a turn that fails in any way leaves the saved chat valid for the next request.
public sealed class LibraryChatRollbackTests : IDisposable
{
    private readonly TempDir _dir = new();
    private readonly SqliteLibraryStore _library;
    private readonly SqliteChatStore _chats;
    private readonly FakeCloudAi _ai = new();
    private readonly LibraryChatAssistant _assistant;

    public LibraryChatRollbackTests()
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
    public async Task A_chat_call_that_throws_leaves_no_user_row_so_a_retry_does_not_duplicate_it()
    {
        var s = await _chats.CreateSessionAsync();
        _ai.ThrowOnCall = 1;

        var result = await _assistant.SendUserMessageAsync(s, "hello");

        Assert.Equal("Something went wrong: boom", result.Error);
        Assert.Empty(await _chats.GetMessagesAsync(s));
    }

    [Fact]
    public async Task A_throw_after_tools_ran_rolls_the_whole_turn_back()
    {
        var s = await _chats.CreateSessionAsync();
        await _chats.AppendMessageAsync(s, "user", "earlier");
        _ai.ChatReplies.Enqueue(FakeCloudAi.Calls(("c1", "list_labels", "{}")));
        _ai.ThrowOnCall = 2;

        var result = await _assistant.SendUserMessageAsync(s, "new");

        Assert.False(result.IsSuccess);
        Assert.Equal(["earlier"], (await _chats.GetMessagesAsync(s)).Select(m => m.Content));
    }

    [Fact]
    public async Task Dangling_tool_calls_and_orphan_tool_rows_are_left_out_of_the_request()
    {
        var s = await _chats.CreateSessionAsync();
        await _chats.AppendMessageAsync(s, "user", "one");
        await _chats.AppendMessageAsync(s, "assistant", "Let me look",
            toolCallsJson: """[{"id":"c1","type":"function","function":{"name":"list_labels","arguments":"{}"}},{"id":"c2","type":"function","function":{"name":"list_playlists","arguments":"{}"}}]""");
        await _chats.AppendMessageAsync(s, "tool", "{}", toolCallId: "c1", toolName: "list_labels"); // c2 never answered
        await _chats.AppendMessageAsync(s, "tool", "{}", toolCallId: "zz", toolName: "list_labels"); // no call
        _ai.ChatReplies.Enqueue(FakeCloudAi.Text("ok"));

        await _assistant.SendUserMessageAsync(s, "two");

        var sent = _ai.ChatRequests.Single();
        Assert.DoesNotContain(sent, m => m.ToolCalls is not null || m.Role == "tool");
        Assert.Equal(["system:", "user:one", "assistant:Let me look", "user:two"], sent.Select(m => $"{m.Role}:{(m.Role == "system" ? "" : m.Content)}"));
    }

    [Fact]
    public async Task Complete_tool_rounds_are_kept()
    {
        var s = await _chats.CreateSessionAsync();
        await _chats.AppendMessageAsync(s, "user", "one");
        await _chats.AppendMessageAsync(s, "assistant", "",
            toolCallsJson: """[{"id":"c1","type":"function","function":{"name":"list_labels","arguments":"{}"}}]""");
        await _chats.AppendMessageAsync(s, "tool", "{}", toolCallId: "c1", toolName: "list_labels");
        await _chats.AppendMessageAsync(s, "assistant", "No labels.");
        _ai.ChatReplies.Enqueue(FakeCloudAi.Text("ok"));

        await _assistant.SendUserMessageAsync(s, "two");

        Assert.Equal(["system", "user", "assistant", "tool", "assistant", "user"], _ai.ChatRequests.Single().Select(m => m.Role));
    }

    [Fact]
    public async Task Cancelling_keeps_messages_that_arrived_meanwhile_from_sync()
    {
        var s = await _chats.CreateSessionAsync();
        _ai.HangFromCall = 1;
        using var cts = new CancellationTokenSource();
        var pending = _assistant.SendUserMessageAsync(s, "mine", cts.Token);
        while (_ai.ChatRequests.Count < 1) await Task.Delay(5);
        await _chats.AppendMessageAsync(s, "user", "from the phone");
        await cts.CancelAsync();

        await Assert.ThrowsAnyAsync<OperationCanceledException>(() => pending);
        Assert.Equal(["from the phone"], (await _chats.GetMessagesAsync(s)).Select(m => m.Content));
    }
}
