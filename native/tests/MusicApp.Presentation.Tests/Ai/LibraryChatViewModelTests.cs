using MusicApp.Core.Ai;
using MusicApp.Core.Library;
using MusicApp.Presentation.Ai;
using MusicApp.Presentation.Tests.Fakes;

namespace MusicApp.Presentation.Tests.Ai;

public sealed class LibraryChatViewModelTests : IDisposable
{
    private readonly string _dir = Directory.CreateTempSubdirectory("chat-vm-").FullName;
    private readonly SqliteLibraryStore _library;
    private readonly SqliteChatStore _chats;
    private readonly FakeCloudAi _cloud = new();
    private readonly FakeAi _ai = new();
    private readonly QueueDispatcher _ui = new();
    private readonly LibraryChatAssistant _assistant;

    public LibraryChatViewModelTests()
    {
        var db = Path.Combine(_dir, "music-app.db");
        _library = SqliteLibraryStore.Open(db);
        _chats = SqliteChatStore.Open(db);
        _assistant = new LibraryChatAssistant(_cloud, _chats, new LibraryChatToolExecutor(_library, _chats, new FakeSearch(), new FakeDownloads()), _library);
    }

    public void Dispose()
    {
        _chats.Dispose();
        _library.Dispose();
        Microsoft.Data.Sqlite.SqliteConnection.ClearAllPools();
        try { Directory.Delete(_dir, true); } catch (IOException) { }
    }

    private LibraryChatViewModel Create() => new(_ai, _chats, _assistant, _ui);

    private static AiResult<ChatMessage> Text(string text) => AiResult<ChatMessage>.Success(new ChatMessage("assistant", text));

    private static AiResult<ChatMessage> Call(string name, string args) =>
        AiResult<ChatMessage>.Success(new ChatMessage("assistant", "", [new ToolCall("c1", "function", new ToolFunctionCall(name, args))]));

    [Fact]
    public async Task Sending_in_a_new_chat_creates_the_session_and_shows_both_turns()
    {
        _cloud.ChatReplies.Enqueue(Text("You have no songs yet."));
        var vm = Create();
        await vm.LoadAsync().DrainingUi(_ui);
        Assert.Empty(vm.Sessions);
        vm.Draft = "  what do I have?  ";

        await vm.SendAsync().DrainingUi(_ui);

        Assert.Equal("", vm.Draft);
        Assert.False(vm.IsSending);
        Assert.Equal([(VisibleChatKind.User, "what do I have?"), (VisibleChatKind.Assistant, "You have no songs yet.")], vm.Messages.Select(m => (m.Kind, m.Text)));
        var session = Assert.Single(vm.Sessions);
        Assert.Equal("what do I have?", session.Title);
        Assert.Same(session, vm.SelectedSession);
    }

    [Fact]
    public async Task The_user_message_shows_at_once_while_the_answer_is_coming()
    {
        _cloud.ChatGate = new TaskCompletionSource();
        var vm = Create();
        await vm.LoadAsync().DrainingUi(_ui);
        vm.Draft = "hi";

        var send = vm.SendAsync();
        _ui.RunAll();
        Assert.True(vm.IsSending);
        Assert.Equal("hi", vm.Messages.Last().Text);
        Assert.False(vm.SendCommand.CanExecute(null));

        _cloud.ChatGate.SetResult();
        await send.DrainingUi(_ui);
        Assert.False(vm.IsSending);
    }

    [Fact]
    public async Task A_failure_shows_the_error_and_gives_the_text_back()
    {
        _cloud.ChatReplies.Enqueue(AiResult<ChatMessage>.Failure("Mistral rate limit reached - wait a moment and try again."));
        var vm = Create();
        await vm.LoadAsync().DrainingUi(_ui);
        vm.Draft = "hello";

        await vm.SendAsync().DrainingUi(_ui);

        Assert.Equal("Mistral rate limit reached - wait a moment and try again.", vm.Error);
        Assert.Equal("hello", vm.Draft);
        Assert.Empty(vm.Messages);
    }

    [Fact]
    public async Task A_delete_waits_for_confirm_and_confirm_deletes()
    {
        var song = await _library.AddSongAsync(new NewSong("Dancing Queen", "ABBA", "v1", Path.Combine(_dir, "v1.m4a"), 1000, null));
        _cloud.ChatReplies.Enqueue(Call("delete_song", $$"""{"song_id":{{song.Id}}}"""));
        _cloud.ChatReplies.Enqueue(Text("Tap Confirm to delete it."));
        var vm = Create();
        await vm.LoadAsync().DrainingUi(_ui);
        vm.Draft = "delete dancing queen";

        await vm.SendAsync().DrainingUi(_ui);

        Assert.True(vm.HasPending);
        Assert.Equal("Delete “Dancing Queen · ABBA” from this PC? This can't be undone.", vm.PendingText);
        Assert.NotNull(await _library.FindByVideoIdAsync("v1"));

        await vm.ConfirmPendingAsync().DrainingUi(_ui);

        Assert.False(vm.HasPending);
        Assert.Null(await _library.FindByVideoIdAsync("v1"));
        Assert.Equal("Deleted “Dancing Queen” from this device.", vm.Messages.Last().Text);
    }

    [Fact]
    public async Task Dismissing_a_pending_delete_keeps_the_song()
    {
        var song = await _library.AddSongAsync(new NewSong("S", "A", "v1", Path.Combine(_dir, "v1.m4a"), 1000, null));
        _cloud.ChatReplies.Enqueue(Call("delete_song", $$"""{"song_id":{{song.Id}}}"""));
        _cloud.ChatReplies.Enqueue(Text("Confirm?"));
        var vm = Create();
        await vm.LoadAsync().DrainingUi(_ui);
        vm.Draft = "delete it";
        await vm.SendAsync().DrainingUi(_ui);

        vm.DismissPendingCommand.Execute(null);

        Assert.False(vm.HasPending);
        Assert.NotNull(await _library.FindByVideoIdAsync("v1"));
    }

    [Fact]
    public async Task Sessions_can_be_switched_renamed_and_deleted()
    {
        var first = await _chats.CreateSessionAsync("First");
        await _chats.AppendMessageAsync(first, "user", "one");
        var second = await _chats.CreateSessionAsync("Second");
        await _chats.AppendMessageAsync(second, "user", "two");
        var vm = Create();
        await vm.LoadAsync().DrainingUi(_ui);
        Assert.Equal(["First", "Second"], vm.Sessions.Select(s => s.Title).Order());

        await vm.SelectAsync(vm.Sessions.Single(s => s.Title == "First")).DrainingUi(_ui);
        Assert.Equal(["one"], vm.Messages.Select(m => m.Text));

        await vm.RenameAsync(vm.Sessions.Single(s => s.Title == "First"), "  Renamed  ").DrainingUi(_ui);
        Assert.Contains(vm.Sessions, s => s.Title == "Renamed");

        await vm.DeleteAsync(vm.Sessions.Single(s => s.Title == "Renamed")).DrainingUi(_ui);
        Assert.Equal(["Second"], vm.Sessions.Select(s => s.Title));
        Assert.Null(vm.SelectedSession);
        Assert.Empty(vm.Messages);
    }

    [Fact]
    public async Task New_chat_clears_the_conversation_until_the_first_message()
    {
        var first = await _chats.CreateSessionAsync("First");
        await _chats.AppendMessageAsync(first, "user", "one");
        var vm = Create();
        await vm.LoadAsync().DrainingUi(_ui);
        await vm.SelectAsync(vm.Sessions[0]).DrainingUi(_ui);

        vm.NewChatCommand.Execute(null);

        Assert.Null(vm.SelectedSession);
        Assert.Empty(vm.Messages);
        Assert.Single(vm.Sessions);
    }

    [Fact]
    public async Task IsEmpty_follows_the_conversation_for_the_hint()
    {
        var vm = Create();
        await vm.LoadAsync().DrainingUi(_ui);
        Assert.True(vm.IsEmpty);
        vm.Draft = "hi";
        await vm.SendAsync().DrainingUi(_ui);
        Assert.False(vm.IsEmpty);
        vm.NewChatCommand.Execute(null);
        Assert.True(vm.IsEmpty);
    }

    [Fact]
    public async Task Chat_readiness_is_the_cloud_providers()
    {
        _ai.ChatReady = AiReadiness.MissingKey(AiProvider.OpenRouter);
        var vm = Create();
        await vm.LoadAsync().DrainingUi(_ui);
        Assert.True(vm.HasProblem);
        Assert.Equal("Library chat needs a cloud AI or a local server: it uses tools that on-device models can't. Add your OpenRouter API key and pick a model in Settings > AI to use this.", vm.StatusText);
        Assert.False(vm.SendCommand.CanExecute(null));
    }

    [Fact]
    public async Task A_chat_request_that_could_not_be_built_never_shows_the_key()
    {
        _cloud.Throws = () => new FormatException("The format of value 'Bearer sk-a,b' is invalid.");
        var vm = Create();
        await vm.LoadAsync().DrainingUi(_ui);
        vm.Draft = "hi";
        await vm.SendAsync().DrainingUi(_ui);
        Assert.NotNull(vm.Error);
        Assert.DoesNotContain("sk-a,b", vm.Error);
        Assert.Contains("characters an API key can't have", vm.Error);
    }
}
