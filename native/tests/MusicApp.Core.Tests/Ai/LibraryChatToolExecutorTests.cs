using System.Text.Json.Nodes;
using MusicApp.Core.Ai;
using MusicApp.Core.Library;
using MusicApp.Core.Tests.Fakes;
using MusicApp.Core.Tests.Support;

namespace MusicApp.Core.Tests.Ai;

// LibraryChatToolExecutor.kt (and LibraryChatToolExecutorDownloadTest.kt, LibraryChatToolsTest.kt) over the real library file.
public sealed class LibraryChatToolExecutorTests : IDisposable
{
    private readonly TempDir _dir = new();
    private readonly SqliteLibraryStore _library;
    private readonly SqliteChatStore _labels;
    private readonly FakeMusicSearch _search = new();
    private readonly FakeDownloads _downloads = new();
    private readonly LibraryChatToolExecutor _tools;
    private long _clock = 1_000;

    public LibraryChatToolExecutorTests()
    {
        _library = SqliteLibraryStore.Open(_dir.File("music-app.db"), new LibraryStoreOptions { Clock = () => DateTimeOffset.FromUnixTimeMilliseconds(_clock += 1000) });
        _labels = SqliteChatStore.Open(_dir.File("music-app.db"));
        _tools = new LibraryChatToolExecutor(_library, _labels, _search, _downloads);
    }

    public void Dispose()
    {
        _labels.Dispose();
        _library.Dispose();
        _dir.Dispose();
    }

    private Task<Song> Add(string title, string artist, string id) =>
        _library.AddSongAsync(new NewSong(title, artist, id, $"/music/{id}.m4a", 1234, null));

    private async Task<JsonObject> Run(string name, string args = "{}") => JsonNode.Parse(await _tools.ExecuteAsync(name, args))!.AsObject();

    [Fact]
    public void The_definitions_cover_the_nineteen_library_actions()
    {
        Assert.Equal(
            ["list_library", "search_library", "list_playlists", "search_playlists", "playlist_songs", "create_playlist", "rename_playlist",
             "delete_playlist", "add_to_playlist", "remove_from_playlist", "delete_song", "toggle_liked", "list_labels", "label_song",
             "unlabel_song", "songs_with_label", "organize_by_artist", "search_online", "download_song"],
            LibraryChatTools.Definitions.Select(t => t.Function.Name));
        Assert.All(LibraryChatTools.Definitions, t => Assert.Equal("function", t.Type));
        var search = LibraryChatTools.Definitions.Single(t => t.Function.Name == "search_library");
        Assert.Equal("""{"type":"object","properties":{"query":{"type":"string","description":"Search text"},"limit":{"type":"integer","description":"Max results (default 30)"}},"required":["query"]}""",
            search.Function.Parameters.ToJsonString());
        Assert.Equal("""{"type":"object","properties":{}}""", LibraryChatTools.Definitions.Single(t => t.Function.Name == "list_playlists").Function.Parameters.ToJsonString());
        Assert.Contains("download_song rejects any video_id it didn't return", LibraryChatTools.SystemPrompt, StringComparison.Ordinal);
    }

    [Fact]
    public async Task Bad_arguments_and_unknown_tools_answer_with_an_error_object()
    {
        Assert.Equal("""{"ok":false,"error":"Invalid tool arguments JSON."}""", await _tools.ExecuteAsync("list_library", "not json"));
        Assert.Equal("""{"ok":false,"error":"Unknown tool: fly"}""", await _tools.ExecuteAsync("fly", "{}"));
        Assert.Equal("""{"ok":false,"error":"song_id is required"}""", await _tools.ExecuteAsync("toggle_liked", "{}"));
        Assert.Equal("""{"ok":false,"error":"query is required"}""", await _tools.ExecuteAsync("search_library", """{"query":" "}"""));
    }

    [Fact]
    public async Task List_library_returns_the_newest_songs_first_in_the_old_shape()
    {
        var older = await Add("Older", "A", "v1");
        var newer = await Add("Newer", "B", "v2");

        Assert.Equal(
            $$"""{"ok":true,"songs":[{"id":{{newer.Id}},"title":"Newer","artist":"B","duration_ms":1234},{"id":{{older.Id}},"title":"Older","artist":"A","duration_ms":1234}],"count":2}""",
            await _tools.ExecuteAsync("list_library", "{}"));
        Assert.Equal(1, (int)(await Run("list_library", """{"limit":1}"""))["count"]!);
        Assert.Equal(1, (int)(await Run("list_library", """{"limit":"1"}"""))["count"]!); // numbers sent as strings still count
    }

    [Fact]
    public async Task Search_library_matches_title_or_artist_ignoring_case()
    {
        await Add("Dancing Queen", "ABBA", "v1");
        await Add("Waterloo", "abba", "v2");
        await Add("Other", "Someone", "v3");

        Assert.Equal(2, (int)(await Run("search_library", """{"query":"Abba"}"""))["count"]!);
        Assert.Equal("Dancing Queen", (string?)(await Run("search_library", """{"query":"queen"}"""))["songs"]![0]!["title"]);
    }

    [Fact]
    public async Task Playlists_are_listed_searched_created_and_renamed()
    {
        var song = await Add("T", "A", "v1");
        var created = await Run("create_playlist", """{"name":"  Road trip "}""");
        var id = (long)created["playlist_id"]!;
        Assert.Equal("Road trip", (string?)created["name"]);
        await _library.ToggleLikeAsync(song.Id);
        Assert.Equal("""{"ok":true,"song_id":1,"title":"T","playlist_id":1}""".Replace("\"playlist_id\":1", $"\"playlist_id\":{id}", StringComparison.Ordinal),
            await _tools.ExecuteAsync("add_to_playlist", $$"""{"playlist_id":{{id}},"song_id":{{song.Id}}}"""));

        var list = await Run("list_playlists");
        var road = list["playlists"]!.AsArray().Single(p => (string?)p!["name"] == "Road trip")!;
        Assert.Equal(1, (int)road["song_count"]!);
        Assert.False((bool)road["is_liked"]!);
        Assert.Contains(list["playlists"]!.AsArray(), p => (bool)p!["is_liked"]! && (string?)p["name"] == "Liked Songs");
        Assert.Equal(1, (int)(await Run("search_playlists", """{"query":"road"}"""))["count"]!);

        var renamed = await Run("rename_playlist", $$"""{"playlist_id":{{id}},"name":"Trip"}""");
        Assert.Equal("Road trip", (string?)renamed["old_name"]);
        var songs = await Run("playlist_songs", $$"""{"playlist_id":{{id}}}""");
        Assert.Equal("Trip", (string?)songs["playlist"]!["name"]);
        Assert.Equal("T", (string?)songs["songs"]![0]!["title"]);
        Assert.Equal("Playlist 999 not found.", (string?)(await Run("playlist_songs", """{"playlist_id":999}"""))["error"]);
        Assert.Equal($"Song 999 not found.", (string?)(await Run("add_to_playlist", $$"""{"playlist_id":{{id}},"song_id":999}"""))["error"]);

        Assert.True((bool)(await Run("remove_from_playlist", $$"""{"playlist_id":{{id}},"song_id":{{song.Id}}}"""))["ok"]!);
        Assert.Empty(await _library.GetPlaylistSongsAsync(id));
    }

    [Fact]
    public async Task Deletes_only_ask_for_confirmation()
    {
        var song = await Add("Hello", "Adele", "v1");
        var playlist = await _library.CreatePlaylistAsync("Mine");
        await _library.ToggleLikeAsync(song.Id);
        var liked = (await _library.GetPlaylistsAsync()).Single(p => p.IsLiked);

        Assert.Equal(
            $$"""{"ok":false,"needs_user_confirm":true,"action":"delete_song","target_id":{{song.Id}},"label":"Hello · Adele","message":"Waiting for you to tap Confirm in the app to delete \"Hello\" by Adele."}""",
            await _tools.ExecuteAsync("delete_song", $$"""{"song_id":{{song.Id}}}"""));
        Assert.Equal("delete_playlist", (string?)(await Run("delete_playlist", $$"""{"playlist_id":{{playlist.Id}}}"""))["action"]);
        Assert.Equal("Cannot delete the Liked Songs playlist.", (string?)(await Run("delete_playlist", $$"""{"playlist_id":{{liked.Id}}}"""))["error"]);

        Assert.Single(await _library.GetSongsAsync());
        Assert.Equal(2, (await _library.GetPlaylistsAsync()).Count);
    }

    [Fact]
    public async Task Liking_and_labels_work_through_tools()
    {
        var song = await Add("T", "A", "v1");
        Assert.True((bool)(await Run("toggle_liked", $$"""{"song_id":{{song.Id}}}"""))["liked"]!);
        Assert.True(await _library.IsLikedAsync(song.Id));

        var labelled = await Run("label_song", $$"""{"song_id":{{song.Id}},"label":"Chill"}""");
        Assert.Equal("Chill", (string?)labelled["label"]);
        Assert.Equal("Chill", (string?)(await Run("list_labels"))["labels"]![0]!["name"]);
        Assert.Equal("T", (string?)(await Run("songs_with_label", """{"label":"chill"}"""))["songs"]![0]!["title"]);
        Assert.True((bool)(await Run("unlabel_song", $$"""{"song_id":{{song.Id}},"label":"chill"}"""))["ok"]!);
        Assert.Equal(0, (int)(await Run("songs_with_label", """{"label":"chill"}"""))["count"]!);
        Assert.Equal("Song 42 not found.", (string?)(await Run("label_song", """{"song_id":42,"label":"x"}"""))["error"]);
    }

    [Fact]
    public async Task Organize_by_artist_plans_then_fills_one_playlist_per_artist()
    {
        await Add("One", "beta", "v1");
        await Add("Two", "Alpha", "v2");
        await Add("Three", "Alpha", "v3");
        await Add("Four", "", "v4");
        var existing = await _library.CreatePlaylistAsync("Alpha");

        var plan = await Run("organize_by_artist", """{"dry_run":true}""");
        Assert.True((bool)plan["dry_run"]!);
        Assert.Equal(["Alpha", "beta", "Unknown Artist"], plan["plan"]!.AsArray().Select(p => (string?)p!["artist"]));
        Assert.Single(await _library.GetPlaylistsAsync());

        var done = await Run("organize_by_artist", """{"artist_query":"alp"}""");
        var alpha = Assert.Single(done["organized"]!.AsArray())!;
        Assert.Equal(existing.Id, (long)alpha["playlist_id"]!);
        Assert.Equal(2, (await _library.GetPlaylistSongsAsync(existing.Id)).Count);
    }

    [Fact]
    public async Task Download_song_rejects_a_video_id_that_was_never_searched()
    {
        var obj = await Run("download_song", """{"video_id":"hallucinated"}""");
        Assert.False((bool)obj["ok"]!);
        Assert.Contains("search_online", (string?)obj["error"], StringComparison.Ordinal);
        Assert.Empty(_downloads.Started);
    }

    [Fact]
    public async Task Download_song_queues_the_exact_candidate_from_search_online()
    {
        _search.Results["blinding lights"] = [FakeMusicSearch.Result("abc123", "The Weeknd - Blinding Lights (Official Video)", "Real Channel")];
        var playlist = await _library.CreatePlaylistAsync("P");

        var found = await Run("search_online", """{"query":"blinding lights","max_results":3}""");
        Assert.Equal(
            """{"video_id":"abc123","title":"The Weeknd - Blinding Lights (Official Video)","channel":"Real Channel","duration_sec":200,"thumbnail_url":"https://i.ytimg.com/vi/abc123/hq.jpg"}""",
            found["candidates"]![0]!.ToJsonString());

        var queued = await Run("download_song", $$"""{"video_id":"abc123","playlist_id":{{playlist.Id}}}""");
        Assert.True((bool)queued["queued"]!);
        Assert.Equal("Real Channel", (string?)queued["artist"]);
        var (result, playlistId) = Assert.Single(_downloads.Started);
        Assert.Equal("abc123", result.VideoId);
        Assert.Equal("Real Channel", result.Artist);
        Assert.Equal(playlist.Id, playlistId);

        await Run("download_song", """{"video_id":"abc123","artist":"The Weeknd"}""");
        Assert.Equal("The Weeknd", _downloads.Started[1].Result.Artist);
        _downloads.Pending["abc123"].SetException(new InvalidOperationException("failed later")); // never surfaces unobserved
    }

    [Fact]
    public async Task A_failing_search_is_an_error_object()
    {
        _search.Fail = new HttpRequestException("offline");
        Assert.Equal("""{"ok":false,"error":"Search failed: offline"}""", await _tools.ExecuteAsync("search_online", """{"query":"x"}"""));
    }

    [Fact]
    public async Task Search_online_caps_results_at_ten()
    {
        _search.Results["x"] = Enumerable.Range(0, 15).Select(i => FakeMusicSearch.Result($"v{i}", $"Song {i}")).ToList();
        Assert.Equal(5, (int)(await Run("search_online", """{"query":"x"}"""))["count"]!);
        Assert.Equal(10, (int)(await Run("search_online", """{"query":"x","max_results":50}"""))["count"]!);
    }
}
