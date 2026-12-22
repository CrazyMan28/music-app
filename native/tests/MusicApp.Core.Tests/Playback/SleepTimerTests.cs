using Microsoft.Extensions.Time.Testing;
using MusicApp.Core.Library;
using MusicApp.Core.Playback;
using MusicApp.Core.Settings;
using MusicApp.Core.Tests.Fakes;

namespace MusicApp.Core.Tests.Playback;

/// <summary>Sleep timer: stop after N minutes or at the end of the song, fading out over the last 10 s.</summary>
public sealed class SleepTimerTests : IDisposable
{
    private static Song S(int i) => new(i, $"Song {i}", "Artist", $"vid{i}", $"/music/vid{i}.m4a", 180_000, DateTimeOffset.UnixEpoch, null);

    private readonly FakeTimeProvider _time = new(DateTimeOffset.UnixEpoch);
    private readonly FakeAudioOutput _audio = new();
    private readonly PlaybackController _player;
    private readonly SleepTimer _sleep;
    private int _changes;

    public SleepTimerTests()
    {
        _player = new PlaybackController(_audio, new FakeMediaControls(), new FakeSettingsStore(new AppSettings { Volume = 0.8 }), new Random(1), _time);
        _sleep = new SleepTimer(_player, _time);
        _sleep.Changed += (_, _) => _changes++;
        _player.PlayQueue([S(1), S(2), S(3)], 0);
    }

    public void Dispose()
    {
        _sleep.Dispose();
        _player.Dispose();
    }

    [Fact]
    public void IsOffUntilStarted()
    {
        Assert.Equal(SleepTimerMode.Off, _sleep.Mode);
        Assert.Null(_sleep.Remaining);
    }

    [Fact]
    public void AfterMinutesItFadesOutAndPauses()
    {
        _sleep.Start(TimeSpan.FromMinutes(30));
        Assert.Equal(SleepTimerMode.After, _sleep.Mode);
        Assert.Equal(TimeSpan.FromMinutes(30), _sleep.Remaining);
        Assert.True(_changes > 0);

        _time.Advance(TimeSpan.FromMinutes(29) + TimeSpan.FromSeconds(45));
        Assert.Equal(1.0, _player.FadeGain); // more than 10 s left: full volume
        Assert.Equal(TimeSpan.FromSeconds(15), _sleep.Remaining);

        _time.Advance(TimeSpan.FromSeconds(10)); // 5 s left
        Assert.Equal(0.5, _player.FadeGain, 1);
        Assert.Equal(0.4, _audio.Volume, 1);
        Assert.True(_player.Current!.IsPlaying);

        _time.Advance(TimeSpan.FromSeconds(6));
        Assert.False(_player.Current!.IsPlaying);
        Assert.Equal(SleepTimerMode.Off, _sleep.Mode);
        Assert.Equal(1.0, _player.FadeGain); // the next Play is at the normal volume
        Assert.Equal(0.8, _audio.Volume, 6);
        Assert.Equal(0.8, _player.Volume, 6);
    }

    [Fact]
    public void CancelRestoresTheVolumeAndKeepsPlaying()
    {
        _sleep.Start(TimeSpan.FromSeconds(20));
        _time.Advance(TimeSpan.FromSeconds(15));
        Assert.True(_player.FadeGain < 1);
        _sleep.Cancel();
        Assert.Equal(SleepTimerMode.Off, _sleep.Mode);
        Assert.Equal(1.0, _player.FadeGain);
        _time.Advance(TimeSpan.FromMinutes(1));
        Assert.True(_player.Current!.IsPlaying);
    }

    [Fact]
    public void StartingAgainReplacesTheTimer()
    {
        _sleep.Start(TimeSpan.FromSeconds(20));
        _sleep.Start(TimeSpan.FromMinutes(5));
        _time.Advance(TimeSpan.FromSeconds(30));
        Assert.True(_player.Current!.IsPlaying);
        Assert.Equal(TimeSpan.FromSeconds(270), _sleep.Remaining);
    }

    [Fact]
    public void ANonPositiveDurationIsRejected()
    {
        Assert.Throws<ArgumentOutOfRangeException>(() => _sleep.Start(TimeSpan.Zero));
    }

    [Fact]
    public void AtTheEndOfTheSongItFadesThenStopsWithTheNextSongReady()
    {
        _sleep.StartEndOfSong();
        Assert.Equal(SleepTimerMode.EndOfSong, _sleep.Mode);
        Assert.True(_player.StopAfterCurrent);

        _audio.Position = TimeSpan.FromSeconds(100);
        _time.Advance(TimeSpan.FromSeconds(1));
        Assert.Equal(TimeSpan.FromSeconds(80), _sleep.Remaining);
        Assert.Equal(1.0, _player.FadeGain);

        _audio.Position = TimeSpan.FromSeconds(175);
        _time.Advance(TimeSpan.FromSeconds(1));
        Assert.Equal(0.5, _player.FadeGain, 1);

        _audio.ClearCalls();
        _audio.RaiseEnded();
        Assert.Equal(S(2), _player.Current!.Song); // ready to go on where it stopped
        Assert.False(_player.Current.IsPlaying);
        Assert.DoesNotContain("play", _audio.Calls);
        Assert.False(_player.StopAfterCurrent);

        _time.Advance(TimeSpan.FromSeconds(1));
        Assert.Equal(SleepTimerMode.Off, _sleep.Mode);
        Assert.Equal(1.0, _player.FadeGain);
    }

    [Fact]
    public void StopAfterTheLastSongRewindsIt()
    {
        _player.PlayAt(2);
        _player.StopAfterCurrent = true;
        _audio.RaiseEnded();
        Assert.Equal(S(3), _player.Current!.Song);
        Assert.False(_player.Current.IsPlaying);
        Assert.Equal(TimeSpan.Zero, _audio.Position);
    }

    [Fact]
    public void CancellingEndOfSongLetsTheQueueGoOn()
    {
        _sleep.StartEndOfSong();
        _sleep.Cancel();
        Assert.False(_player.StopAfterCurrent);
        _audio.RaiseEnded();
        Assert.True(_player.Current!.IsPlaying);
        Assert.Equal(S(2), _player.Current.Song);
    }

    /// <summary>A clock that runs <see cref="During"/> once, the next time it is read: a user's click landing mid-tick.</summary>
    private sealed class InterruptingTime : FakeTimeProvider
    {
        public InterruptingTime() : base(DateTimeOffset.UnixEpoch) { }
        public Action? During { get; set; }
        public override DateTimeOffset GetUtcNow()
        {
            var during = During;
            During = null;
            during?.Invoke();
            return base.GetUtcNow();
        }
    }

    [Fact]
    public void ACancelDuringATickIsNotUndoneByThatTicksFade()
    {
        var time = new InterruptingTime();
        using var sleep = new SleepTimer(_player, time);
        sleep.Start(TimeSpan.FromSeconds(30));
        time.Advance(TimeSpan.FromSeconds(25));
        Assert.True(_player.FadeGain < 1);

        time.During = sleep.Cancel; // the tick has read "on", the user cancels, then the tick writes its fade
        time.Advance(SleepTimer.TickInterval);

        Assert.Equal(SleepTimerMode.Off, sleep.Mode);
        Assert.Equal(1.0, _player.FadeGain);
    }

    [Fact]
    public void ARestartDuringTheFinalTickIsNotStoppedByIt()
    {
        var time = new InterruptingTime();
        using var sleep = new SleepTimer(_player, time);
        sleep.Start(TimeSpan.FromSeconds(10));
        time.Advance(TimeSpan.FromSeconds(9.9));

        time.During = () => sleep.Start(TimeSpan.FromMinutes(30)); // the old timer's last tick is under way
        time.Advance(SleepTimer.TickInterval);

        Assert.True(_player.Current!.IsPlaying);
        Assert.Equal(SleepTimerMode.After, sleep.Mode);
        Assert.Equal(1.0, _player.FadeGain);
    }

    [Fact]
    public void EndOfSongKeepsTheFadeWhilePausedSoPlayDoesNotBlipAtFullVolume()
    {
        _sleep.StartEndOfSong();
        _audio.Position = TimeSpan.FromSeconds(175); // 5 s left
        _time.Advance(SleepTimer.TickInterval);
        Assert.Equal(0.5, _player.FadeGain, 1);

        _player.Pause();
        _time.Advance(SleepTimer.TickInterval);
        Assert.Equal(0.5, _player.FadeGain, 1);
        _player.Play();
        Assert.Equal(0.4, _audio.Volume, 1);
    }

    [Fact]
    public void StoppingThePlayerEndsAnEndOfSongTimer()
    {
        _sleep.StartEndOfSong();
        _player.Stop();
        Assert.False(_player.StopAfterCurrent);
        _time.Advance(SleepTimer.TickInterval);
        Assert.Equal(SleepTimerMode.Off, _sleep.Mode);

        _player.PlayQueue([S(1), S(2)], 0);
        _audio.RaiseEnded();
        Assert.True(_player.Current!.IsPlaying); // no leftover "stop after this song"
    }
}
