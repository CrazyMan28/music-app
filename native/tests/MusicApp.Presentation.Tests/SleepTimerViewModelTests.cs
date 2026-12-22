using Microsoft.Extensions.Time.Testing;
using MusicApp.Core.Playback;
using MusicApp.Presentation.Tests.Fakes;

namespace MusicApp.Presentation.Tests;

public sealed class SleepTimerViewModelTests : IDisposable
{
    private readonly FakeTimeProvider _time = new(DateTimeOffset.Parse("2026-12-22T20:00:00Z", System.Globalization.CultureInfo.InvariantCulture));
    private readonly SilentAudioOutput _audio = new();
    private readonly FakeLibrary _library = new();
    private readonly PlaybackController _player;
    private readonly SleepTimer _timer;

    public SleepTimerViewModelTests()
    {
        _player = new PlaybackController(_audio, new NoMediaControls(), new FakeSettings(), time: _time);
        _timer = new SleepTimer(_player, _time);
    }

    public void Dispose()
    {
        _timer.Dispose();
        _player.Dispose();
    }

    private SleepTimerViewModel Create() => new(_timer, new ImmediateDispatcher());

    private void PlaySomething()
    {
        var song = _library.Add("Song", "Artist");
        _player.PlayQueue([song], 0);
    }

    [Fact]
    public void Offers_15_30_45_and_60_minutes()
    {
        var vm = Create();
        Assert.Equal([15, 30, 45, 60], vm.Options.Select(o => o.Minutes));
        Assert.Equal("15 minutes", vm.Options[0].Label);
        Assert.Equal("1 hour", vm.Options[3].Label);
    }

    [Fact]
    public void Off_at_first()
    {
        var vm = Create();
        Assert.False(vm.IsActive);
        Assert.Equal("Off", vm.StatusText);
        Assert.Equal("", vm.IndicatorText);
        Assert.Equal("Sleep timer", vm.ButtonLabel);
    }

    [Fact]
    public void Counts_down_after_it_starts()
    {
        PlaySomething();
        var vm = Create();
        vm.StartCommand.Execute(30);

        Assert.True(vm.IsActive);
        Assert.Equal("30:00", vm.IndicatorText);
        Assert.Equal("Music stops in 30:00", vm.StatusText);
        Assert.Equal("Sleep timer: 30:00 left", vm.ButtonLabel);

        _time.Advance(TimeSpan.FromSeconds(75));
        vm.Tick();
        Assert.Equal("28:45", vm.IndicatorText);
    }

    [Fact]
    public void End_of_song()
    {
        PlaySomething();
        var vm = Create();
        vm.EndOfSongCommand.Execute(null);

        Assert.True(vm.IsActive);
        Assert.Equal(SleepTimerMode.EndOfSong, _timer.Mode);
        Assert.Equal("End of song", vm.IndicatorText);
        Assert.Equal("Music stops at the end of this song", vm.StatusText);
    }

    [Fact]
    public void Cancel_turns_it_off()
    {
        PlaySomething();
        var vm = Create();
        vm.StartCommand.Execute(15);
        vm.CancelCommand.Execute(null);

        Assert.False(vm.IsActive);
        Assert.Equal(SleepTimerMode.Off, _timer.Mode);
        Assert.Equal("", vm.IndicatorText);
        Assert.False(vm.CancelCommand.CanExecute(null));
    }

    [Fact]
    public void Shows_off_once_the_music_has_stopped()
    {
        PlaySomething();
        var vm = Create();
        vm.StartCommand.Execute(15);
        Assert.True(vm.CancelCommand.CanExecute(null));

        _time.Advance(TimeSpan.FromMinutes(15) + SleepTimer.TickInterval);

        Assert.False(vm.IsActive);
        Assert.Equal("Off", vm.StatusText);
        Assert.False(_player.Current!.IsPlaying);
    }

    [Fact]
    public void Starting_from_elsewhere_shows_here()
    {
        PlaySomething();
        var vm = Create();
        _timer.Start(TimeSpan.FromMinutes(45));
        Assert.True(vm.IsActive);
        Assert.Equal("45:00", vm.IndicatorText);
    }
}
