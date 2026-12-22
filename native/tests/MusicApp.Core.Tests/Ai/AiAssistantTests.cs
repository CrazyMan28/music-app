using MusicApp.Core.Ai;
using MusicApp.Core.Online;
using MusicApp.Core.Settings;
using MusicApp.Core.Tests.Fakes;

namespace MusicApp.Core.Tests.Ai;

// SongAiTest.kt, plus AskViewModel's lookups (Name that song candidates, Discover matches).
public sealed class AiAssistantTests
{
    private readonly FakeSettingsStore _settings = new();
    private readonly FakeSecretStore _secrets = new();
    private readonly FakeCloudAi _cloud = new();
    private readonly FakeOnDeviceAi _local = new();
    private readonly FakeMusicSearch _search = new();
    private readonly AiAssistant _ai;
    private static readonly InstalledModel Tiny = new("tiny", "Tiny model", "/models/tiny.gguf", ChatFormat.ChatMl, 4096, Custom: false);

    public AiAssistantTests() => _ai = new AiAssistant(_settings, _secrets, _cloud, _local, _local, _search);

    private void OnDevice(InstalledModel? model = null)
    {
        _settings.Update(s => s with { AiEngine = AiEngine.OnDevice });
        _local.ActiveModel = model ?? Tiny;
    }

    [Fact]
    public void Cloud_readiness_needs_the_selected_providers_key()
    {
        Assert.Equal(AiReadiness.MissingKey(AiProvider.Mistral), _ai.Readiness());
        _secrets.Set(AiSecretNames.MistralApiKey, "k");
        Assert.Equal(AiReadiness.Ready(AiEngine.Cloud, null, AiProvider.Mistral), _ai.Readiness());
        Assert.True(_ai.Readiness().IsReady);

        _ai.SelectCloud(AiProvider.OpenRouter);
        Assert.Equal(AiReadiness.MissingKey(AiProvider.OpenRouter), _ai.Readiness());
        Assert.Equal((AiEngine.Cloud, AiProvider.OpenRouter), (_settings.Current.AiEngine, _settings.Current.AiProvider));
    }

    [Fact]
    public void A_local_server_needs_a_model_but_no_key()
    {
        _ai.SelectCloud(AiProvider.LocalServer);
        Assert.False(_ai.Readiness().IsReady);
        _settings.Update(s => s with { LocalServerModel = "some-model" });
        Assert.Equal(AiReadiness.Ready(AiEngine.Cloud, null, AiProvider.LocalServer), _ai.Readiness());
    }

    [Fact]
    public void On_device_readiness_needs_a_downloaded_model()
    {
        _ai.SelectOnDevice();
        Assert.Equal(AiEngine.OnDevice, _settings.Current.AiEngine);
        Assert.Equal(AiReadiness.MissingModel, _ai.Readiness());
        _local.ActiveModel = Tiny;
        Assert.Equal(AiReadiness.Ready(AiEngine.OnDevice, "Tiny model"), _ai.Readiness());
    }

    [Fact]
    public void Library_chat_always_uses_the_cloud_providers_readiness()
    {
        OnDevice();
        Assert.Equal(AiReadiness.MissingKey(AiProvider.Mistral), _ai.ChatReadiness());
        _secrets.Set(AiSecretNames.MistralApiKey, "k");
        Assert.Equal(AiReadiness.Ready(AiEngine.Cloud, null, AiProvider.Mistral), _ai.ChatReadiness());
    }

    [Fact]
    public void Readiness_changes_are_announced_for_settings_and_model_changes()
    {
        var raised = 0;
        _ai.ReadinessChanged += (_, _) => raised++;
        _ai.SelectOnDevice();
        _local.RaiseChanged();
        Assert.Equal(2, raised);
    }

    [Fact]
    public void Api_keys_go_to_the_secret_store_never_the_settings()
    {
        _ai.SetApiKey(AiProvider.OpenRouter, "  sk-or-123  ");
        Assert.Equal("sk-or-123", _secrets.Get(AiSecretNames.OpenRouterApiKey));
        Assert.DoesNotContain("sk-or-123", System.Text.Json.JsonSerializer.Serialize(_settings.Current), StringComparison.Ordinal);
        _ai.SetApiKey(AiProvider.OpenRouter, " ");
        Assert.Null(_secrets.Get(AiSecretNames.OpenRouterApiKey));
        Assert.Throws<ArgumentException>(() => _ai.SetApiKey(AiProvider.LocalServer, "x"));
    }

    [Fact]
    public void Using_an_on_device_model_picks_it_and_switches_the_engine()
    {
        _ai.UseOnDeviceModel("phi-4-mini-gguf");
        Assert.Equal(("phi-4-mini-gguf", AiEngine.OnDevice), (_settings.Current.ActiveLocalModel, _settings.Current.AiEngine));
    }

    [Fact]
    public async Task The_cloud_engine_goes_to_the_cloud_client()
    {
        _cloud.SongQuery = t => AiResult<SongQuery>.Success(SongQuery.Manual("Cloud " + t, "A"));
        _cloud.Recommend = t => AiResult<AiRecommendations>.Success(new AiRecommendations(t, []));
        Assert.Equal("Cloud hum", (await _ai.ResolveSongQueryAsync("hum")).Value!.Title);
        Assert.Equal("gym", (await _ai.RecommendSongsAsync("gym")).Value!.Summary);
        Assert.Empty(_local.Calls);
    }

    [Fact]
    public async Task On_device_name_that_song_uses_the_song_query_prompt_and_parser()
    {
        OnDevice();
        _local.Answer = (_, _) => """{"title":"Blinding Lights","artist":"The Weeknd","alternates":[],"search_query":"The Weeknd Blinding Lights"}""";

        var result = await _ai.ResolveSongQueryAsync("  that 80s synth song  ");

        Assert.Equal("Blinding Lights", result.Value!.Title);
        var call = Assert.Single(_local.Calls);
        Assert.Equal((Tiny, AiPrompts.SongQuery.Trim(), "  that 80s synth song  "), call);
    }

    [Fact]
    public async Task On_device_discover_asks_for_fewer_songs()
    {
        OnDevice();
        _local.Answer = (_, _) => """{"summary":"Energy","songs":[{"title":"Stronger","artist":"Kanye West","reason":"Pump"}]}""";

        var result = await _ai.RecommendSongsAsync("gym");

        Assert.Equal("Stronger", Assert.Single(result.Value!.Songs).Title);
        Assert.Equal(AiPrompts.LocalDiscovery, _local.Calls[0].System);
        Assert.Contains("an array of 6 objects", AiPrompts.LocalDiscovery, StringComparison.Ordinal);
    }

    [Fact]
    public async Task On_device_failures_reach_the_screen_as_words()
    {
        OnDevice();
        _local.ActiveModel = null;
        Assert.Equal("Download an on-device model first (Settings › On-device models).", (await _ai.ResolveSongQueryAsync("x")).Error);

        _local.ActiveModel = Tiny;
        _local.Answer = (_, _) => "   ";
        Assert.Equal("Tiny model returned no answer. Try again, or try a bigger model.", (await _ai.ResolveSongQueryAsync("x")).Error);

        _local.Answer = (_, _) => "I think it's a song.";
        Assert.Equal("Tiny model gave an answer the app couldn't read. Try again or rephrase - bigger models are more reliable.",
            (await _ai.RecommendSongsAsync("x")).Error);

        _local.Error = new LocalLlmException("Not enough free memory to load Tiny model.");
        Assert.Equal("Not enough free memory to load Tiny model.", (await _ai.ResolveSongQueryAsync("x")).Error);

        _local.Error = new InvalidOperationException("boom");
        Assert.Equal("Tiny model couldn't run: boom", (await _ai.ResolveSongQueryAsync("x")).Error);
    }

    [Fact]
    public async Task Cancelling_an_on_device_question_is_not_turned_into_an_error()
    {
        OnDevice();
        _local.Error = new OperationCanceledException();
        await Assert.ThrowsAnyAsync<OperationCanceledException>(() => _ai.ResolveSongQueryAsync("x"));
    }

    [Fact]
    public async Task Candidates_try_the_search_query_then_the_fallbacks_and_rank_the_real_track_first()
    {
        var query = new SongQuery("Hello", "Adele", [new SongAlternate("Hello", "Lionel Richie")], "Adele Hello official");
        _search.Results["Hello Lionel Richie"] =
        [
            FakeMusicSearch.Result("r1", "Hello reaction video", "Some Guy"),
            FakeMusicSearch.Result("a1", "Adele - Hello (Official Music Video)", "Adele"),
        ];

        var result = await _ai.FindCandidatesAsync(query);

        Assert.Equal(["Adele Hello official", "Hello Lionel Richie"], _search.Queries);
        Assert.Equal(["a1", "r1"], result.Value!.Select(r => r.VideoId));
    }

    [Fact]
    public async Task No_candidates_anywhere_is_an_empty_list_and_a_failed_search_says_why()
    {
        var empty = await _ai.FindCandidatesAsync(SongQuery.Manual("Nothing", ""));
        Assert.Empty(empty.Value!);

        _search.Fail = new HttpRequestException("offline");
        Assert.Equal("Search failed: offline", (await _ai.FindCandidatesAsync(SongQuery.Manual("x", ""))).Error);
    }

    [Fact]
    public async Task Name_that_song_describes_then_finds_candidates()
    {
        _cloud.SongQuery = _ => AiResult<SongQuery>.Success(new SongQuery("Hello", "Adele", [], "Adele Hello"));
        _search.Results["Adele Hello"] = [FakeMusicSearch.Result("a1", "Adele - Hello", "Adele")];

        var result = await _ai.NameThatSongAsync("hello from the other side");

        Assert.Equal("Hello", result.Value!.Query.Title);
        Assert.Equal("a1", Assert.Single(result.Value.Candidates).VideoId);

        _cloud.SongQuery = _ => AiResult<SongQuery>.Failure("Mistral is busy right now.");
        Assert.Equal("Mistral is busy right now.", (await _ai.NameThatSongAsync("x")).Error);
        Assert.Equal("Message is empty.", (await _ai.NameThatSongAsync("  ")).Error);
    }

    [Fact]
    public async Task Discover_matches_look_each_suggestion_up_for_its_best_video()
    {
        var songs = new[]
        {
            new SongRecommendation("Stronger", "Kanye West", "r"),
            new SongRecommendation("Lose Yourself", "Eminem", "r"),
            new SongRecommendation("Unknown", "Nobody", "r"),
        };
        _search.Results["Stronger Kanye West"] = [FakeMusicSearch.Result("k1", "Kanye West - Stronger", "Kanye West")];
        _search.Results["Lose Yourself Eminem"] = [FakeMusicSearch.Result("e1", "Eminem - Lose Yourself", "Eminem"), FakeMusicSearch.Result("e2", "x")];

        var matches = await _ai.FindMatchesAsync(songs);

        Assert.Equal("k1", matches[songs[0].Key]!.VideoId);
        Assert.Equal("e1", matches[songs[1].Key]!.VideoId);
        Assert.Null(matches[songs[2].Key]);
        Assert.Equal(3, matches.Count);
    }

    [Fact]
    public async Task A_failed_lookup_is_just_not_found()
    {
        _search.Fail = new HttpRequestException("offline");
        Assert.Null(await _ai.FindMatchAsync(new SongRecommendation("a", "b", "c")));
    }
}
