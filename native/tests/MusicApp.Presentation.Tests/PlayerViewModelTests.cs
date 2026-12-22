using MusicApp.Core.Library;
using MusicApp.Core.Playback;
using MusicApp.Presentation.Tests.Fakes;

namespace MusicApp.Presentation.Tests;

public class PlayerViewModelTests
{
    private readonly FakeLibrary _library = new();
    private readonly FakePlayer _player = new();

    private PlayerViewModel Create() => new(_player, _library, new ImmediateDispatcher());

    private Song Playing(bool isPlaying = true, double positionSeconds = 30, double durationSeconds = 200)
    {
        var song = _library.Add("Title", "Artist");
        song = song with { ThumbnailUrl = "https://i.ytimg.com/vi/x/hq.jpg" };
        _player.Current = new NowPlaying(song, isPlaying, TimeSpan.FromSeconds(positionSeconds), TimeSpan.FromSeconds(durationSeconds));
        return song;
    }

    [Fact]
    public void Nothing_playing_shows_an_empty_bar()
    {
        var vm = Create();
        Assert.False(vm.HasSong);
        Assert.Equal("", vm.Title);
        Assert.Equal("0:00", vm.PositionText);
        Assert.Equal("Play", vm.PlayPauseLabel);
    }

    [Fact]
    public async Task Shows_the_current_song_and_its_times()
    {
        Playing();
        var vm = Create();
        _player.Raise();
        await vm.PendingLikeLookup;

        Assert.True(vm.HasSong);
        Assert.Equal("Title", vm.Title);
        Assert.Equal("Artist", vm.Artist);
        Assert.Equal("https://i.ytimg.com/vi/x/hq.jpg", vm.ArtworkUrl);
        Assert.True(vm.IsPlaying);
        Assert.Equal("Pause", vm.PlayPauseLabel);
        Assert.Equal(30, vm.PositionSeconds);
        Assert.Equal(200, vm.DurationSeconds);
        Assert.Equal("0:30", vm.PositionText);
        Assert.Equal("3:20", vm.DurationText);
    }

    [Fact]
    public void Tick_moves_the_position_but_not_while_the_user_drags_the_slider()
    {
        Playing(positionSeconds: 10);
        var vm = Create();
        _player.Raise();

        _player.Current = _player.Current! with { Position = TimeSpan.FromSeconds(11) };
        vm.Tick();
        Assert.Equal(11, vm.PositionSeconds);

        vm.BeginSeek();
        _player.Current = _player.Current with { Position = TimeSpan.FromSeconds(12) };
        vm.Tick();
        Assert.Equal(11, vm.PositionSeconds);

        vm.EndSeek(150);
        Assert.Equal(TimeSpan.FromSeconds(150), _player.LastSeek);
        Assert.Equal(150, vm.PositionSeconds);
        Assert.Equal("2:30", vm.PositionText);
    }

    [Fact]
    public void A_new_song_moves_the_position_before_the_length()
    {
        Playing(positionSeconds: 250, durationSeconds: 300);
        var vm = Create();
        _player.Raise();
        var order = new List<string?>();
        vm.PropertyChanged += (_, e) => order.Add(e.PropertyName);

        var next = _library.Add("Short", "B");
        _player.Current = new NowPlaying(next, true, TimeSpan.FromSeconds(100), TimeSpan.FromSeconds(120));
        _player.Raise();

        Assert.Equal(100, vm.PositionSeconds);
        Assert.Equal(120, vm.DurationSeconds);
        Assert.True(order.IndexOf(nameof(PlayerViewModel.PositionSeconds)) < order.IndexOf(nameof(PlayerViewModel.DurationSeconds)));
    }

    [Fact]
    public void Buttons_drive_the_player()
    {
        Playing();
        var vm = Create();

        vm.PlayPauseCommand.Execute(null);
        vm.NextCommand.Execute(null);
        vm.PreviousCommand.Execute(null);

        Assert.Equal(["TogglePlayPause", "Next", "Previous"], _player.Calls);
    }

    [Fact]
    public void Shuffle_repeat_and_volume_are_read_from_and_written_to_the_player()
    {
        _player.Shuffle = true;
        _player.Repeat = RepeatMode.All;
        _player.Volume = 0.5;
        var vm = Create();

        Assert.True(vm.Shuffle);
        Assert.Equal(RepeatMode.All, vm.Repeat);
        Assert.Equal(50, vm.Volume);

        vm.Shuffle = false;
        vm.Volume = 25;
        Assert.False(_player.Shuffle);
        Assert.Equal(0.25, _player.Volume, 3);
    }

    [Fact]
    public void Repeat_cycles_off_all_one()
    {
        var vm = Create();
        Assert.Equal(RepeatMode.Off, vm.Repeat);
        Assert.Equal("Repeat: off", vm.RepeatLabel);

        vm.CycleRepeatCommand.Execute(null);
        Assert.Equal(RepeatMode.All, _player.Repeat);
        Assert.Equal("Repeat: all", vm.RepeatLabel);

        vm.CycleRepeatCommand.Execute(null);
        Assert.Equal(RepeatMode.One, _player.Repeat);
        Assert.Equal("Repeat: one song", vm.RepeatLabel);

        vm.CycleRepeatCommand.Execute(null);
        Assert.Equal(RepeatMode.Off, _player.Repeat);
    }

    [Fact]
    public async Task Like_reflects_and_toggles_the_current_song()
    {
        var song = Playing();
        _library.AddPlaylist(Playlist.LikedName, song);
        var vm = Create();
        _player.Raise();
        await vm.PendingLikeLookup;
        Assert.True(vm.IsLiked);

        await vm.ToggleLikeAsync();
        Assert.False(vm.IsLiked);
        Assert.False(await _library.IsLikedAsync(song.Id));
    }

    [Fact]
    public void A_playback_error_shows_until_the_next_song()
    {
        Playing();
        var vm = Create();
        _player.Raise();

        _player.RaiseError("This file can't be played");
        Assert.Equal("This file can't be played", vm.ErrorMessage);
        Assert.True(vm.HasError);

        _player.Current = new NowPlaying(_library.Add("Next", "B"), true, TimeSpan.Zero, TimeSpan.FromSeconds(10));
        _player.Raise();
        Assert.Null(vm.ErrorMessage);
        Assert.False(vm.HasError);
    }

    [Fact]
    public void Like_without_a_song_does_nothing()
    {
        var vm = Create();
        Assert.False(vm.ToggleLikeCommand.CanExecute(null));
    }

    [Fact]
    public void Mute_remembers_the_volume_and_unmute_brings_it_back()
    {
        _player.Volume = 0.8;
        var vm = Create();
        Assert.False(vm.IsMuted);
        Assert.Equal("Mute", vm.MuteLabel);

        vm.ToggleMuteCommand.Execute(null);
        Assert.Equal(0, _player.Volume);
        Assert.True(vm.IsMuted);
        Assert.Equal("Unmute", vm.MuteLabel);

        vm.ToggleMuteCommand.Execute(null);
        Assert.Equal(0.8, _player.Volume, 3);
        Assert.False(vm.IsMuted);
    }

    [Fact]
    public void The_mute_button_and_the_mute_key_share_one_memory()
    {
        using var player = new PlaybackController(new SilentAudioOutput(), new NoMediaControls(), new FakeSettings());
        player.Volume = 0.8;
        var shortcuts = new PlayerShortcuts(player);
        var vm = new PlayerViewModel(player, _library, new ImmediateDispatcher());

        shortcuts.Execute(ShortcutAction.Mute); // M
        Assert.True(vm.IsMuted);
        vm.ToggleMuteCommand.Execute(null);     // the button
        Assert.Equal(0.8, player.Volume, 3);
        Assert.Equal(80, vm.Volume, 3);

        vm.ToggleMuteCommand.Execute(null);
        shortcuts.Execute(ShortcutAction.Mute);
        Assert.Equal(0.8, player.Volume, 3);
    }

    [Fact]
    public void Unmute_from_a_volume_dragged_to_zero_goes_to_half()
    {
        _player.Volume = 0;
        var vm = Create();
        Assert.True(vm.IsMuted);
        vm.ToggleMuteCommand.Execute(null);
        Assert.Equal(0.5, _player.Volume, 3);
    }

    [Fact]
    public void Volume_changed_elsewhere_updates_mute()
    {
        var vm = Create();
        _player.Volume = 0;
        _player.Raise();
        Assert.True(vm.IsMuted);
    }

    [Fact]
    public void Tray_tooltip_is_title_and_artist()
    {
        var vm = Create();
        Assert.Equal("MusicApp", vm.TrayToolTip);

        Playing();
        _player.Raise();
        Assert.Equal("Title — Artist", vm.TrayToolTip);

        _player.Current = _player.Current! with { Song = _player.Current.Song with { Artist = " " } };
        _player.Raise();
        Assert.Equal("Title", vm.TrayToolTip);
    }

    [Fact]
    public void Tray_tooltip_fits_the_notification_area_limit()
    {
        var song = _library.Add(new string('a', 200), new string('b', 50));
        _player.Current = new NowPlaying(song, true, TimeSpan.Zero, TimeSpan.FromSeconds(10));
        var vm = Create();
        _player.Raise();
        Assert.True(vm.TrayToolTip.Length <= PlayerViewModel.MaxTrayToolTip, vm.TrayToolTip.Length.ToString());
        Assert.EndsWith("…", vm.TrayToolTip);
    }

    [Fact]
    public void Artwork_comes_from_the_now_playing_cover()
    {
        var song = _library.Add("T", "A") with { ThumbnailUrl = "  https://i.ytimg.com/vi/y/hq.jpg " };
        _player.Current = new NowPlaying(song, true, TimeSpan.Zero, TimeSpan.FromSeconds(10));
        var vm = Create();
        Assert.Equal("https://i.ytimg.com/vi/y/hq.jpg", vm.ArtworkUrl);

        _player.Current = _player.Current with { Song = song with { ThumbnailUrl = "   " } };
        _player.Raise();
        Assert.Null(vm.ArtworkUrl);
    }
}
