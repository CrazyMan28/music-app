using MusicApp.Core.Presence;
using MusicApp.Core.Tests.Fakes;
using MusicApp.Core.Tests.Support;

namespace MusicApp.Core.Tests;

public sealed class CoreServicesTests
{
    private static CoreServicesOptions Offline(FakeDiscordPresence discord) => new()
    {
        Discord = discord,
        YouTube = new FakeYouTubeClient(),
        LegacyLikedPlaylistId = () => null,
        LegacyAi = () => null,
        LegacySyncPreferences = _ => null,
        Secrets = new FakeSecretStore(),
    };

    [Fact]
    public async Task Creates_a_working_library_in_the_data_folder()
    {
        using var temp = new TempDirectory();
        var paths = new global::MusicApp.Core.Platform.AppPaths(temp.Path);

        await using var core = await CoreServices.CreateAsync(paths, new FakeAudioOutput(), new FakeMediaControls(), Offline(new FakeDiscordPresence()));

        Assert.True(File.Exists(paths.DatabaseFile));
        Assert.Equal(0, core.StartupReport.SongCount);
        Assert.Empty(await core.Library.GetSongsAsync());
        Assert.Same(paths, core.Paths);
    }

    [Fact]
    public async Task The_data_folder_is_owner_only_on_linux()
    {
        if (OperatingSystem.IsWindows()) return;
        using var temp = new TempDirectory();
        var paths = new global::MusicApp.Core.Platform.AppPaths(Path.Combine(temp.Path, "musicapp"));

        await using var core = await CoreServices.CreateAsync(paths, new FakeAudioOutput(), new FakeMediaControls(), Offline(new FakeDiscordPresence()));

        Assert.Equal(UnixFileMode.UserRead | UnixFileMode.UserWrite | UnixFileMode.UserExecute, File.GetUnixFileMode(paths.DataDirectory));
    }

    [Fact]
    public async Task Songs_left_in_the_music_folder_are_recovered_at_startup()
    {
        using var temp = new TempDirectory();
        var paths = new global::MusicApp.Core.Platform.AppPaths(temp.Path);
        Directory.CreateDirectory(paths.MusicDirectory);
        TestAudio.WriteSilentWav(Path.Combine(paths.MusicDirectory, "dQw4w9WgXcQ.wav"));

        await using var core = await CoreServices.CreateAsync(paths, new FakeAudioOutput(), new FakeMediaControls(), Offline(new FakeDiscordPresence()));

        Assert.Equal(1, core.StartupReport.RecoveredSongs);
        Assert.Equal("dQw4w9WgXcQ", Assert.Single(await core.Library.GetSongsAsync()).SourceVideoId);
    }

    [Fact]
    public async Task Playing_a_song_is_shared_on_Discord_only_when_the_setting_is_on()
    {
        using var temp = new TempDirectory();
        var paths = new global::MusicApp.Core.Platform.AppPaths(temp.Path);
        Directory.CreateDirectory(paths.MusicDirectory);
        TestAudio.WriteSilentWav(Path.Combine(paths.MusicDirectory, "dQw4w9WgXcQ.wav"));
        var discord = new FakeDiscordPresence();

        await using var core = await CoreServices.CreateAsync(paths, new FakeAudioOutput(), new FakeMediaControls(), Offline(discord));
        var songs = await core.Library.GetSongsAsync();

        core.Player.PlayQueue(songs, 0);
        await core.WhenPresenceIdleAsync();
        Assert.Empty(discord.Shown);

        core.Settings.Update(s => s with { ShareOnDiscord = true });
        await core.WhenPresenceIdleAsync();
        Assert.Equal("dQw4w9WgXcQ", discord.Shown[^1].Title);
    }

    [Fact]
    public async Task Startup_resumes_a_session_whose_song_has_tags_TagLib_chokes_on()
    {
        using var temp = new TempDirectory();
        var paths = new global::MusicApp.Core.Platform.AppPaths(temp.Path);
        Directory.CreateDirectory(paths.MusicDirectory);
        var file = Path.Combine(paths.MusicDirectory, "dQw4w9WgXcQ.wav");
        TestAudio.WriteSilentWav(file);
        long id;
        await using (var first = await CoreServices.CreateAsync(paths, new FakeAudioOutput(), new FakeMediaControls(), Offline(new FakeDiscordPresence())))
            id = Assert.Single(await first.Library.GetSongsAsync()).Id;
        new global::MusicApp.Core.Playback.PlaybackSessionStore(paths.PlaybackSessionFile)
            .Save(new global::MusicApp.Core.Playback.PlaybackSnapshot([id], [0], false, 0, 5_000));
        var loudness = new FakeLoudnessAnalyzer { ThrowWith = () => new IndexOutOfRangeException("damaged tag frame") };
        loudness.Throws.Add(Assert.Single(Directory.GetFiles(paths.MusicDirectory)));

        await using var core = await CoreServices.CreateAsync(paths, new FakeAudioOutput(), new FakeMediaControls(),
            Offline(new FakeDiscordPresence()) with { Loudness = loudness });

        Assert.Equal(id, core.Player.Current?.Song.Id);
    }

    [Fact]
    public async Task Disposing_saves_the_final_position_before_closing_sync_and_Discord()
    {
        // The app gives shutdown 3 s: a slow sync or Discord must not cost the place in the song.
        using var temp = new TempDirectory();
        var paths = new global::MusicApp.Core.Platform.AppPaths(temp.Path);
        Directory.CreateDirectory(paths.MusicDirectory);
        TestAudio.WriteSilentWav(Path.Combine(paths.MusicDirectory, "dQw4w9WgXcQ.wav"));
        var audio = new FakeAudioOutput();
        var discord = new FakeDiscordPresence();
        var core = await CoreServices.CreateAsync(paths, audio, new FakeMediaControls(), Offline(discord));
        core.Player.PlayQueue(await core.Library.GetSongsAsync(), 0);
        audio.Position = TimeSpan.FromSeconds(42);
        var store = new global::MusicApp.Core.Playback.PlaybackSessionStore(paths.PlaybackSessionFile);
        long? savedWhenDiscordClosed = null;
        discord.Disposing = () => savedWhenDiscordClosed = store.Load()?.PositionMs;

        await core.DisposeAsync();

        Assert.Equal(42_000, savedWhenDiscordClosed);
    }

    [Fact]
    public async Task Disposing_releases_the_audio_output_and_Discord_and_can_run_twice()
    {
        using var temp = new TempDirectory();
        var audio = new FakeAudioOutput();
        var discord = new FakeDiscordPresence();
        var core = await CoreServices.CreateAsync(new global::MusicApp.Core.Platform.AppPaths(temp.Path), audio, new FakeMediaControls(), Offline(discord));

        await core.DisposeAsync();
        await core.DisposeAsync();

        Assert.True(audio.Disposed);
        Assert.Contains("dispose", discord.Log);
    }

    [Fact]
    public async Task Disposing_on_a_blocked_UI_thread_finishes_quickly_and_closes_everything()
    {
        using var temp = new TempDirectory();
        var paths = new global::MusicApp.Core.Platform.AppPaths(temp.Path);
        Directory.CreateDirectory(paths.MusicDirectory);
        await File.WriteAllBytesAsync(Path.Combine(paths.MusicDirectory, "dQw4w9WgXcQ.m4a"), [0]);
        var audio = new FakeAudioOutput();
        var media = new FakeMediaControls();
        var discord = new DiscordIpcPresence(CoreServices.DiscordApplicationId, new FakeDiscordServer(), 1, TimeSpan.FromSeconds(15), TimeSpan.FromSeconds(5));
        var core = await CoreServices.CreateAsync(paths, audio, media, Offline(new FakeDiscordPresence()) with { Discord = discord });
        await discord.ConnectAsync();
        Assert.Equal(DiscordState.Connected, discord.Status.State);
        core.Player.PlayQueue(await core.Library.GetSongsAsync(), 0);

        // The Linux app's shutdown used to block the GLib main thread like this, whose context never runs posts.
        var (completed, elapsed) = BlockedUiThread.Wait(() => core.DisposeAsync().AsTask(), TimeSpan.FromSeconds(5));

        Assert.True(completed, "DisposeAsync never completed");
        Assert.True(elapsed < TimeSpan.FromSeconds(2), $"took {elapsed}");
        Assert.Equal(DiscordState.Off, discord.Status.State);
        Assert.False(audio.HasListeners); // the player detached
        Assert.True(audio.Disposed);
        Assert.True(media.Disposed);
        await Assert.ThrowsAsync<ObjectDisposedException>(() => core.Library.GetSongsAsync());
    }

    [Fact]
    public async Task The_AI_services_are_wired_to_the_library_file_the_models_folder_and_the_injected_handler()
    {
        using var temp = new TempDirectory();
        var paths = new global::MusicApp.Core.Platform.AppPaths(temp.Path);
        var api = new FakeJsonApi
        {
            Handler = _ => FakeJsonApi.Json("""{"choices":[{"message":{"role":"assistant","content":"{\"title\":\"Hello\",\"artist\":\"Adele\",\"alternates\":[],\"search_query\":\"Adele Hello\"}"}}]}"""),
        };
        var secrets = new FakeSecretStore();
        secrets.Set(global::MusicApp.Core.Ai.AiSecretNames.MistralApiKey, "mk-test");

        await using var core = await CoreServices.CreateAsync(paths, new FakeAudioOutput(), new FakeMediaControls(),
            Offline(new FakeDiscordPresence()) with { Secrets = secrets, AiHttpHandler = api, LlamaBackend = new FakeLlamaBackend() });

        Assert.Equal(Path.Combine(temp.Path, "models"), core.Models.Directory);
        Assert.True(core.Ai.Readiness().IsReady);
        var guess = await core.Ai.ResolveSongQueryAsync("hello from the other side");
        Assert.Equal("Hello", guess.Value!.Title);
        Assert.Equal("Bearer mk-test", Assert.Single(api.Requests).Headers["Authorization"]);

        var session = await core.Chats.CreateSessionAsync();
        Assert.Equal("New chat", (await core.Chats.FindSessionAsync(session))!.Title);
        Assert.NotNull(core.ChatAssistant);
        Assert.NotNull(core.CloudAi);
        Assert.NotNull(core.Labels);
    }

    [Fact]
    public async Task The_old_apps_AI_setup_is_imported_at_startup()
    {
        using var temp = new TempDirectory();
        var secrets = new FakeSecretStore();
        var legacy = new global::MusicApp.Core.Ai.LegacyAiValues(
            new Dictionary<string, string> { ["openrouter_api_key"] = "sk-or-1" }, "CLOUD", "OPENROUTER", null);

        await using var core = await CoreServices.CreateAsync(new global::MusicApp.Core.Platform.AppPaths(temp.Path), new FakeAudioOutput(),
            new FakeMediaControls(), Offline(new FakeDiscordPresence()) with { Secrets = secrets, LegacyAi = () => legacy });

        Assert.Equal("sk-or-1", secrets.Get(global::MusicApp.Core.Ai.AiSecretNames.OpenRouterApiKey));
        Assert.Equal(global::MusicApp.Core.Ai.AiProvider.OpenRouter, core.Settings.Current.AiProvider);
        Assert.True(core.Settings.Current.LegacyAiImported);
    }

    [Fact]
    public async Task Deleting_a_model_frees_it_in_the_engine_and_disposing_frees_the_loaded_one()
    {
        using var temp = new TempDirectory();
        var paths = new global::MusicApp.Core.Platform.AppPaths(temp.Path);
        var backend = new FakeLlamaBackend();
        var core = await CoreServices.CreateAsync(paths, new FakeAudioOutput(), new FakeMediaControls(),
            Offline(new FakeDiscordPresence()) with { LlamaBackend = backend });
        Directory.CreateDirectory(core.Models.Directory);
        await File.WriteAllTextAsync(Path.Combine(core.Models.Directory, "a.gguf"), "gguf");
        await File.WriteAllTextAsync(Path.Combine(core.Models.Directory, "b.gguf"), "gguf");
        core.Models.Refresh();
        var (a, b) = (core.Models.Installed[0], core.Models.Installed[1]);

        await core.OnDeviceAi.GenerateAsync(a, "s", "u");
        Assert.True(await core.Models.DeleteAsync(a));
        Assert.Equal(1, backend.Closed);

        await core.OnDeviceAi.GenerateAsync(b, "s", "u");
        await core.DisposeAsync();
        await core.DisposeAsync();
        Assert.Equal(2, backend.Closed);
        await Assert.ThrowsAsync<ObjectDisposedException>(() => core.Chats.GetSessionsAsync());
    }
}
