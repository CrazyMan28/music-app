using MusicApp.Core.Library;
using MusicApp.Core.Platform;
using MusicApp.Core.Playback;
using MusicApp.Core.Settings;
using MusicApp.Presentation.Tests.Fakes;

namespace MusicApp.Presentation.Tests;

/// <summary>Settings → Playback, Window, Keyboard shortcuts and the Discord card preview.</summary>
public sealed class SettingsPlaybackTests : IDisposable
{
    private readonly string _dir = Directory.CreateTempSubdirectory("musicapp-settings-playback-").FullName;
    private readonly FakePlayer _player = new();
    private FakeSettings _settings = new();

    public void Dispose() => Directory.Delete(_dir, recursive: true);

    private SettingsViewModel Create(bool crossfadeSupported = false, ShortcutMap? shortcuts = null) =>
        new(_settings, new FakeDiscord(), new AppPaths(_dir), new FakeShell(), new ImmediateDispatcher(), "0.3.0",
            player: _player, crossfadeSupported: crossfadeSupported, shortcuts: shortcuts);

    [Fact]
    public void Playback_switches_read_the_settings()
    {
        _settings = new FakeSettings(new AppSettings
        {
            ResumePlaybackOnStart = false,
            PauseWhenHeadphonesUnplugged = false,
            ResumeWhenHeadphonesReconnect = true,
            ResumeWhenHeadphonesReconnectSeconds = 60,
            NormalizeVolume = false,
            CrossfadeSeconds = 5,
            CloseToTray = true,
        });
        var vm = Create();

        Assert.False(vm.ResumePlaybackOnStart);
        Assert.False(vm.PauseWhenHeadphonesUnplugged);
        Assert.True(vm.ResumeWhenHeadphonesReconnect);
        Assert.Equal(60, vm.ResumeWhenHeadphonesReconnectSeconds);
        Assert.False(vm.NormalizeVolume);
        Assert.Equal(5, vm.CrossfadeSeconds);
        Assert.True(vm.CloseToTray);
    }

    [Fact]
    public void Playback_switches_save_at_once()
    {
        var vm = Create();
        vm.ResumePlaybackOnStart = false;
        vm.PauseWhenHeadphonesUnplugged = false;
        vm.ResumeWhenHeadphonesReconnect = true;
        vm.ResumeWhenHeadphonesReconnectSeconds = 120;
        vm.NormalizeVolume = false;
        vm.CrossfadeSeconds = 8;
        vm.CloseToTray = true;

        var s = _settings.Current;
        Assert.False(s.ResumePlaybackOnStart);
        Assert.False(s.PauseWhenHeadphonesUnplugged);
        Assert.True(s.ResumeWhenHeadphonesReconnect);
        Assert.Equal(120, s.ResumeWhenHeadphonesReconnectSeconds);
        Assert.False(s.NormalizeVolume);
        Assert.Equal(8, s.CrossfadeSeconds);
        Assert.True(s.CloseToTray);
    }

    [Fact]
    public void Reading_the_settings_saves_nothing()
    {
        _settings = new FakeSettings(new AppSettings { CrossfadeSeconds = 3, CloseToTray = true });
        Create();
        Assert.Equal(0, _settings.Saves);
    }

    [Fact]
    public void Resume_on_reconnect_needs_pause_on_unplug()
    {
        var vm = Create();
        Assert.True(vm.CanResumeWhenHeadphonesReconnect);
        vm.PauseWhenHeadphonesUnplugged = false;
        Assert.False(vm.CanResumeWhenHeadphonesReconnect);
    }

    [Fact]
    public void Reconnect_window_choices()
    {
        var vm = Create();
        Assert.Equal([10, 30, 60, 120, 300], vm.ReconnectWindowChoices.Select(c => c.Seconds));
        Assert.Equal("30 seconds", vm.ReconnectWindowChoices[1].Label);
        Assert.Equal("5 minutes", vm.ReconnectWindowChoices[4].Label);
        Assert.Equal(1, vm.ReconnectWindowIndex); // the default 30 s

        vm.ReconnectWindowIndex = 3;
        Assert.Equal(120, _settings.Current.ResumeWhenHeadphonesReconnectSeconds);
    }

    [Fact]
    public void A_reconnect_window_not_in_the_list_picks_the_closest()
    {
        _settings = new FakeSettings(new AppSettings { ResumeWhenHeadphonesReconnectSeconds = 45 });
        var vm = Create();
        Assert.Equal(30, vm.ReconnectWindowChoices[vm.ReconnectWindowIndex].Seconds);
        Assert.Equal(0, _settings.Saves);
    }

    [Fact]
    public void Crossfade_is_clamped_and_described()
    {
        var vm = Create(crossfadeSupported: true);
        Assert.True(vm.CrossfadeSupported);
        Assert.Equal("Off", vm.CrossfadeText);

        vm.CrossfadeSeconds = 40;
        Assert.Equal(Crossfade.MaxSeconds, _settings.Current.CrossfadeSeconds);
        Assert.Equal(Crossfade.MaxSeconds, vm.CrossfadeSeconds);
        Assert.Equal("12 s", vm.CrossfadeText);

        vm.CrossfadeSeconds = -1;
        Assert.Equal(0, _settings.Current.CrossfadeSeconds);
    }

    [Fact]
    public void Crossfade_is_hidden_when_the_output_cannot_do_it()
    {
        Assert.False(Create().CrossfadeSupported);
    }

    [Fact]
    public void Changes_made_elsewhere_show_up()
    {
        var vm = Create();
        _settings.Update(s => s with { NormalizeVolume = false, CloseToTray = true });
        Assert.False(vm.NormalizeVolume);
        Assert.True(vm.CloseToTray);
    }

    [Fact]
    public void Lists_the_keyboard_shortcuts()
    {
        var vm = Create();
        Assert.Contains(vm.Shortcuts, r => r.Label == "Play or pause" && r.Keys == "Space");
        Assert.Contains(vm.Shortcuts, r => r.Label == "Mini player" && r.Keys == "Ctrl+M");
    }

    [Fact]
    public void The_Discord_preview_waits_for_a_song()
    {
        var vm = Create();
        Assert.False(vm.HasDiscordPreview);
        Assert.Equal("Play a song to see how your Discord profile will look.", vm.DiscordPreviewText);
    }

    [Fact]
    public void The_Discord_preview_shows_the_card_others_see()
    {
        var song = new Song(7, "Morning Light (Official Video)", "The Test Band", "abc_DEF-123", @"C:\m\a.m4a", 185_000, DateTimeOffset.UnixEpoch, "https://i.ytimg.com/vi/abc/hq.jpg");
        _player.Current = new NowPlaying(song, true, TimeSpan.FromSeconds(10), TimeSpan.FromSeconds(185));
        var vm = Create();

        Assert.True(vm.HasDiscordPreview);
        Assert.Equal("Listening to Morning Light", vm.DiscordPreviewHeading);
        Assert.Equal("Morning Light", vm.DiscordPreviewTitle);
        Assert.Equal("by The Test Band", vm.DiscordPreviewState);
        Assert.Equal("https://i.ytimg.com/vi/abc/hq.jpg", vm.DiscordPreviewArtworkUrl);
        Assert.Equal("Listen on YouTube Music", vm.DiscordPreviewButton);
        Assert.True(vm.HasDiscordPreviewButton);
        Assert.Equal("Listening to Morning Light · by The Test Band · button: Listen on YouTube Music", vm.DiscordPreviewText);
    }

    [Fact]
    public void The_Discord_preview_follows_play_and_pause()
    {
        var song = new Song(7, "Song", "Band", "", @"C:\m\a.m4a", 185_000, DateTimeOffset.UnixEpoch, null);
        _player.Current = new NowPlaying(song, true, TimeSpan.Zero, TimeSpan.FromSeconds(185));
        var vm = Create();
        Assert.False(vm.HasDiscordPreviewButton); // no YouTube id, no button

        _player.Current = _player.Current with { IsPlaying = false };
        _player.Raise();
        Assert.Equal("Paused · Band", vm.DiscordPreviewState);
        Assert.Null(vm.DiscordPreviewArtworkUrl);
    }
}
