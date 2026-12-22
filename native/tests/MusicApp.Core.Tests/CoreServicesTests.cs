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
}
