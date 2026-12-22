using MusicApp.Core.Platform;
using MusicApp.Core.Presence;
using MusicApp.Core.Settings;
using MusicApp.Presentation.Tests.Fakes;

namespace MusicApp.Presentation.Tests;

public sealed class SettingsViewModelTests : IDisposable
{
    private readonly string _dir = Directory.CreateTempSubdirectory("musicapp-settings-vm-").FullName;
    private readonly FakeDiscord _discord = new();
    private readonly FakeShell _shell = new();
    private FakeSettings _settings = new();

    public void Dispose() => Directory.Delete(_dir, recursive: true);

    private SettingsViewModel Create() =>
        new(_settings, _discord, new AppPaths(_dir), _shell, new ImmediateDispatcher(), "0.3.0");

    [Fact]
    public void Theme_reads_and_saves_the_setting()
    {
        _settings = new FakeSettings(new AppSettings { Theme = ThemeChoice.Dark });
        var vm = Create();
        Assert.Equal(2, vm.ThemeIndex);

        vm.ThemeIndex = 1;
        Assert.Equal(ThemeChoice.Light, _settings.Current.Theme);
    }

    [Fact]
    public void Pause_when_another_app_plays_saves_the_setting()
    {
        var vm = Create();
        Assert.True(vm.PauseWhenOtherAppPlays);

        vm.PauseWhenOtherAppPlays = false;
        Assert.False(_settings.Current.PauseWhenOtherAppPlays);
    }

    // The engine (PresenceController) connects and disconnects when the setting changes; the screen
    // only saves it, so the two never race.
    [Fact]
    public void Turning_on_Discord_sharing_only_saves_the_setting()
    {
        var vm = Create();
        Assert.False(vm.ShareOnDiscord);

        vm.ShareOnDiscord = true;

        Assert.True(_settings.Current.ShareOnDiscord);
        Assert.Equal(0, _discord.Connects);
        Assert.Equal("Not connected", vm.DiscordStatusText);
    }

    [Fact]
    public void Turning_off_Discord_sharing_only_saves_the_setting()
    {
        _settings = new FakeSettings(new AppSettings { ShareOnDiscord = true });
        var vm = Create();

        vm.ShareOnDiscord = false;

        Assert.False(_settings.Current.ShareOnDiscord);
        Assert.Equal(0, _discord.Disconnects);
        Assert.Equal("Not sharing", vm.DiscordStatusText);
    }

    [Fact]
    public async Task Startup_leaves_connecting_to_the_engine()
    {
        _settings = new FakeSettings(new AppSettings { ShareOnDiscord = true });
        var vm = Create();
        await vm.InitializeAsync();
        Assert.Equal(0, _discord.Connects);
    }

    [Theory]
    [InlineData(DiscordState.Connecting, null, null, "Connecting to Discord…", false)]
    [InlineData(DiscordState.Connected, "crazyman", null, "Connected as crazyman", true)]
    [InlineData(DiscordState.Connected, null, null, "Connected", true)]
    [InlineData(DiscordState.DiscordNotRunning, null, null, "Discord isn't running. Open the Discord app, then select Retry.", true)]
    [InlineData(DiscordState.Problem, null, "pipe closed", "Couldn't connect to Discord: pipe closed", true)]
    public void Discord_status_is_shown_live(DiscordState state, string? user, string? message, string expected, bool canConnect)
    {
        _settings = new FakeSettings(new AppSettings { ShareOnDiscord = true });
        var vm = Create();

        _discord.SetStatus(new DiscordStatus(state, user, message));

        Assert.Equal(expected, vm.DiscordStatusText);
        Assert.Equal(canConnect, vm.CanConnectDiscord);
    }

    [Fact]
    public void The_button_says_Retry_after_a_problem_and_reconnects()
    {
        _settings = new FakeSettings(new AppSettings { ShareOnDiscord = true });
        var vm = Create();
        Assert.Equal("Connect", vm.ConnectButtonText);

        _discord.SetStatus(new DiscordStatus(DiscordState.DiscordNotRunning));
        Assert.Equal("Retry", vm.ConnectButtonText);

        vm.ConnectDiscordCommand.Execute(null);
        Assert.Equal(1, _discord.Connects);
    }

    [Fact]
    public void The_connect_button_is_off_while_sharing_is_off()
    {
        var vm = Create();
        Assert.False(vm.CanConnectDiscord);
        Assert.False(vm.ConnectDiscordCommand.CanExecute(null));
    }

    [Fact]
    public async Task Storage_shows_the_data_folder_and_music_size()
    {
        var music = Path.Combine(_dir, "music");
        Directory.CreateDirectory(music);
        await File.WriteAllBytesAsync(Path.Combine(music, "a.m4a"), new byte[1536]);
        await File.WriteAllBytesAsync(Path.Combine(music, "b.webm"), new byte[512]);
        var vm = Create();

        await vm.InitializeAsync();

        Assert.Equal(_dir, vm.DataFolder);
        Assert.Equal(Format.Size(2048), vm.MusicSizeText);

        vm.OpenDataFolderCommand.Execute(null);
        Assert.Equal($"OpenFolder({_dir})", _shell.Calls.Single());
    }

    [Fact]
    public async Task A_missing_music_folder_is_zero_bytes()
    {
        var vm = Create();
        await vm.InitializeAsync();
        Assert.Equal(Format.Size(0), vm.MusicSizeText);
    }

    [Fact]
    public void About_shows_the_version()
    {
        var vm = Create();
        Assert.Equal("Version 0.3.0", vm.VersionText);
    }

    [Fact]
    public void Changes_made_elsewhere_show_up()
    {
        var vm = Create();
        _settings.Update(s => s with { ShareOnDiscord = true, Theme = ThemeChoice.Light });
        Assert.True(vm.ShareOnDiscord);
        Assert.Equal(1, vm.ThemeIndex);
    }
}
