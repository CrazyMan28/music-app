using Microsoft.Data.Sqlite;
using MusicApp.Core.Ai;
using MusicApp.Core.Library;
using MusicApp.Core.Tests.Support;

namespace MusicApp.Core.Tests.Ai;

// Semantics of ChatRepository.kt, ChatDao.kt and LabelRepository.kt over the shared Room v3 file.
public sealed class SqliteChatStoreTests : IDisposable
{
    private readonly TempDir _dir = new();
    private readonly SqliteLibraryStore _library;
    private long _now = 1_700_000_000_000;
    private readonly SqliteChatStore _chats;

    public SqliteChatStoreTests()
    {
        _library = SqliteLibraryStore.Open(_dir.File("music-app.db"));
        _chats = SqliteChatStore.Open(_dir.File("music-app.db"), new ChatStoreOptions { Clock = () => DateTimeOffset.FromUnixTimeMilliseconds(_now) });
    }

    public void Dispose()
    {
        _chats.Dispose();
        _library.Dispose();
        _dir.Dispose();
    }

    private string Schema()
    {
        using var db = new SqliteConnection($"Data Source={_dir.File("music-app.db")};Mode=ReadOnly;Pooling=False");
        db.Open();
        using var cmd = db.CreateCommand();
        cmd.CommandText = "SELECT group_concat(sql, ';') FROM (SELECT sql FROM sqlite_master WHERE sql IS NOT NULL ORDER BY name)";
        return (string)cmd.ExecuteScalar()!;
    }

    private T Scalar<T>(string sql)
    {
        using var db = new SqliteConnection($"Data Source={_dir.File("music-app.db")};Mode=ReadOnly;Pooling=False");
        db.Open();
        using var cmd = db.CreateCommand();
        cmd.CommandText = sql;
        return (T)cmd.ExecuteScalar()!;
    }

    [Fact]
    public async Task A_new_session_is_called_New_chat_and_has_no_sync_id()
    {
        var id = await _chats.CreateSessionAsync();

        var session = (await _chats.FindSessionAsync(id))!;
        Assert.Equal("New chat", session.Title);
        Assert.Equal(_now, session.CreatedAt.ToUnixTimeMilliseconds());
        Assert.Equal(_now, session.UpdatedAt.ToUnixTimeMilliseconds());
        Assert.Equal(1L, Scalar<long>("SELECT COUNT(*) FROM chat_sessions WHERE syncId IS NULL"));
    }

    [Fact]
    public async Task Sessions_are_listed_most_recently_updated_first_and_a_message_touches_its_session()
    {
        var first = await _chats.CreateSessionAsync("First");
        _now += 10;
        var second = await _chats.CreateSessionAsync("Second");
        _now += 10;
        await _chats.AppendMessageAsync(first, "user", "hi");

        Assert.Equal([first, second], (await _chats.GetSessionsAsync()).Select(s => s.Id));
        Assert.Equal(_now, (await _chats.FindSessionAsync(first))!.UpdatedAt.ToUnixTimeMilliseconds());
    }

    [Fact]
    public async Task Messages_keep_their_tool_fields_in_order()
    {
        var s = await _chats.CreateSessionAsync();
        var a = await _chats.AppendMessageAsync(s, "assistant", "", toolCallsJson: "[{\"id\":\"c1\"}]");
        var t = await _chats.AppendMessageAsync(s, "tool", "{\"ok\":true}", toolCallId: "c1", toolName: "list_library");

        var messages = await _chats.GetMessagesAsync(s);
        Assert.Equal([a, t], messages.Select(m => m.Id));
        Assert.Equal("[{\"id\":\"c1\"}]", messages[0].ToolCallsJson);
        Assert.Equal(("c1", "list_library"), (messages[1].ToolCallId, messages[1].ToolName));
        Assert.Equal(s, messages[1].SessionId);
    }

    [Fact]
    public async Task The_first_user_message_titles_a_default_session_only()
    {
        var s = await _chats.CreateSessionAsync();
        await _chats.MaybeAutoTitleAsync(s, "  Make me a playlist\nfor the gym with lots of energy and some old school hip hop  ");
        Assert.Equal("Make me a playlist for the gym with lots of ener", (await _chats.FindSessionAsync(s))!.Title); // 48 characters

        await _chats.MaybeAutoTitleAsync(s, "something else");
        Assert.StartsWith("Make me", (await _chats.FindSessionAsync(s))!.Title, StringComparison.Ordinal);
    }

    [Fact]
    public async Task Renaming_to_blank_restores_New_chat()
    {
        var s = await _chats.CreateSessionAsync("Old");
        await _chats.RenameSessionAsync(s, "  Gym  ");
        Assert.Equal("Gym", (await _chats.FindSessionAsync(s))!.Title);
        await _chats.RenameSessionAsync(s, "   ");
        Assert.Equal("New chat", (await _chats.FindSessionAsync(s))!.Title);
    }

    [Fact]
    public async Task Deleting_a_session_deletes_its_messages()
    {
        var s = await _chats.CreateSessionAsync();
        await _chats.AppendMessageAsync(s, "user", "hi");
        await _chats.DeleteSessionAsync(s);

        Assert.Null(await _chats.FindSessionAsync(s));
        Assert.Equal(0L, Scalar<long>("SELECT COUNT(*) FROM chat_messages"));
    }

    [Fact]
    public async Task A_turn_can_be_dropped_from_a_message_on()
    {
        var s = await _chats.CreateSessionAsync();
        var keep = await _chats.AppendMessageAsync(s, "user", "one");
        var drop = await _chats.AppendMessageAsync(s, "user", "two");
        await _chats.AppendMessageAsync(s, "assistant", "three");

        await _chats.DeleteFromMessageAsync(s, drop);
        Assert.Equal([keep], (await _chats.GetMessagesAsync(s)).Select(m => m.Id));
        await _chats.DeleteMessageAsync(keep);
        Assert.Empty(await _chats.GetMessagesAsync(s));
    }

    [Fact]
    public async Task Changes_are_announced_with_the_session_id()
    {
        var seen = new List<long>();
        _chats.Changed += (_, id) => seen.Add(id);
        var s = await _chats.CreateSessionAsync();
        await _chats.AppendMessageAsync(s, "user", "x");
        Assert.Equal([s, s], seen);
    }

    [Fact]
    public async Task Labels_are_created_once_matched_case_insensitively_and_sorted()
    {
        var song = await _library.AddSongAsync(new NewSong("T", "A", "vid1", "/m/vid1.m4a", 1000, null));
        var other = await _library.AddSongAsync(new NewSong("U", "B", "vid2", "/m/vid2.m4a", 1000, null));

        var workout = await _chats.AddLabelToSongAsync(song.Id, " workout ");
        var again = await _chats.AddLabelToSongAsync(song.Id, "WORKOUT");
        await _chats.AddLabelToSongAsync(other.Id, "chill");

        Assert.Equal(workout, again);
        Assert.Equal("workout", workout.Name);
        Assert.Equal(["chill", "workout"], (await _chats.GetLabelsAsync()).Select(l => l.Name));
        Assert.Equal([song.Id], await _chats.SongIdsWithLabelAsync("Workout"));
        Assert.Equal(1L, Scalar<long>("SELECT COUNT(*) FROM song_labels WHERE labelId = " + workout.Id));

        Assert.True(await _chats.RemoveLabelFromSongAsync(song.Id, "workout"));
        Assert.False(await _chats.RemoveLabelFromSongAsync(song.Id, "never-made"));
        Assert.Empty(await _chats.SongIdsWithLabelAsync("workout"));
    }

    [Fact]
    public async Task Labelling_a_missing_song_fails_with_the_old_words()
    {
        var e = await Assert.ThrowsAsync<InvalidOperationException>(() => _chats.AddLabelToSongAsync(99, "x"));
        Assert.Equal("Song 99 not found.", e.Message);
        await Assert.ThrowsAsync<ArgumentException>(() => _chats.AddLabelToSongAsync(99, "  "));
    }

    [Fact]
    public async Task The_schema_is_never_altered()
    {
        var before = Schema();
        var s = await _chats.CreateSessionAsync();
        await _chats.AppendMessageAsync(s, "user", "hi");
        await _chats.DeleteSessionAsync(s);
        using (SqliteChatStore.Open(_dir.File("music-app.db"))) { }
        Assert.Equal(before, Schema());
    }

    [Fact]
    public async Task A_read_only_store_reads_but_refuses_writes()
    {
        var s = await _chats.CreateSessionAsync("Kept");
        using var ro = SqliteChatStore.Open(_dir.File("music-app.db"), new ChatStoreOptions { ReadOnly = true });

        Assert.Equal("Kept", Assert.Single(await ro.GetSessionsAsync()).Title);
        await Assert.ThrowsAsync<InvalidOperationException>(() => ro.CreateSessionAsync());
    }
}
