using Microsoft.Extensions.Time.Testing;
using MusicApp.Core.Library;
using MusicApp.Core.Playback;
using MusicApp.Core.Settings;
using MusicApp.Core.Tests.Fakes;

namespace MusicApp.Core.Tests.Playback;

/// <summary>
/// The player. Queue/next/previous/repeat-at-the-end rules from the old PC player
/// (shared/src/desktopMain/.../playback/DesktopPlaybackManager.kt: next and previous wrap around, repeat
/// Off stops after the last song, All wraps, One replays); the rest from the native spec.
/// </summary>
public sealed class PlaybackControllerTests : IDisposable
{
    private readonly FakeAudioOutput _audio = new();
    private readonly FakeMediaControls _media = new();
    private readonly FakeSettingsStore _settings;
    private readonly PlaybackController _player;
    private int _changes;

    private static readonly Song[] Songs = Enumerable.Range(1, 5)
        .Select(i => new Song(i, $"Song {i}", "Artist", $"vid{i}", $"/music/vid{i}.m4a", 180_000, DateTimeOffset.UnixEpoch, null))
        .ToArray();

    public PlaybackControllerTests() : this(new AppSettings()) { }

    private PlaybackControllerTests(AppSettings initial)
    {
        _settings = new FakeSettingsStore(initial);
        _player = new PlaybackController(_audio, _media, _settings, new Random(1234));
        _player.Changed += (_, _) => Interlocked.Increment(ref _changes);
    }

    public void Dispose() => _player.Dispose();

    private static PlaybackController With(AppSettings s, out FakeAudioOutput audio) =>
        new(audio = new FakeAudioOutput(), new FakeMediaControls(), new FakeSettingsStore(s), new Random(1));

    private IReadOnlyList<long> QueueIds => _player.Queue.Select(s => s.Id).ToList();

    [Fact]
    public void StartsWithTheSavedVolumeShuffleAndRepeat()
    {
        using var p = With(new AppSettings { Volume = 0.3, Shuffle = true, Repeat = RepeatMode.All }, out var audio);
        Assert.Equal(0.3, audio.Volume);
        Assert.Equal(0.3, p.Volume);
        Assert.True(p.Shuffle);
        Assert.Equal(RepeatMode.All, p.Repeat);
        Assert.Null(p.Current);
        Assert.Empty(p.Queue);
        Assert.Equal(-1, p.QueueIndex);
    }

    [Fact]
    public void PlayQueueOpensAndPlaysTheChosenSong()
    {
        _player.PlayQueue(Songs, 2);
        Assert.Equal(["open:/music/vid3.m4a", "play"], _audio.Calls);
        Assert.Equal(Songs[2], _player.Current!.Song);
        Assert.True(_player.Current.IsPlaying);
        Assert.Equal(TimeSpan.FromMinutes(3), _player.Current.Duration);
        Assert.Equal(Songs.Select(s => s.Id), QueueIds);
        Assert.Equal(2, _player.QueueIndex);
        Assert.Equal(Songs[2], _media.Last!.Song);
        Assert.True(_media.Last.IsPlaying);
        Assert.True(_changes > 0);
    }

    [Fact]
    public void AnEmptyQueueDoesNothingAndTheStartIndexIsClamped()
    {
        _player.PlayQueue([], 0);
        Assert.Null(_player.Current);
        Assert.Empty(_audio.Calls);
        _player.PlayQueue(Songs, 99);
        Assert.Equal(Songs[4], _player.Current!.Song);
    }

    [Fact]
    public void NextAndPreviousWrapAround()
    {
        _player.PlayQueue(Songs, 4);
        _player.Next();
        Assert.Equal(Songs[0], _player.Current!.Song);
        _player.Previous();
        Assert.Equal(Songs[4], _player.Current!.Song);
    }

    [Fact]
    public void PreviousRestartsTheSongWhenMoreThanThreeSecondsIn()
    {
        _player.PlayQueue(Songs, 2);
        _audio.Position = TimeSpan.FromSeconds(3.5);
        _audio.ClearCalls();
        _player.Previous();
        Assert.Equal(Songs[2], _player.Current!.Song);
        Assert.Equal(["seek:0"], _audio.Calls);

        _audio.Position = TimeSpan.FromSeconds(3);
        _player.Previous();
        Assert.Equal(Songs[1], _player.Current!.Song);
    }

    [Fact]
    public void PlayAtJumpsToThatQueuePosition()
    {
        _player.PlayQueue(Songs, 0);
        _player.PlayAt(3);
        Assert.Equal(Songs[3], _player.Current!.Song);
        Assert.Equal(3, _player.QueueIndex);
        _player.PlayAt(9); // out of range: ignored
        Assert.Equal(Songs[3], _player.Current!.Song);
    }

    [Fact]
    public void PlayNextGoesRightAfterTheCurrentSongAndAddToQueueAtTheEnd()
    {
        _player.PlayQueue(Songs[..3], 0);
        var extra = Songs[4];
        _player.PlayNext(extra);
        _player.AddToQueue(Songs[3]);
        Assert.Equal([1L, 5, 2, 3, 4], QueueIds);
        Assert.Equal(Songs[0], _player.Current!.Song); // still playing the same one
        Assert.Single(_audio.Opened);
        _player.Next();
        Assert.Equal(extra, _player.Current!.Song);
    }

    [Fact]
    public void PlayNextOrAddToQueueWithNothingLoadedStartsPlaying()
    {
        _player.AddToQueue(Songs[1]);
        Assert.Equal(Songs[1], _player.Current!.Song);
        Assert.True(_player.Current.IsPlaying);
        _player.Stop();
        _player.PlayNext(Songs[2]);
        Assert.Equal(Songs[2], _player.Current!.Song);
    }

    [Fact]
    public void ShuffleKeepsTheCurrentSongAndReshufflesTheRestAndOffRestoresTheOrder()
    {
        _player.PlayQueue(Songs, 2);
        _audio.ClearCalls();
        _player.Shuffle = true;

        Assert.Equal(Songs[2], _player.Current!.Song);
        Assert.Equal(0, _player.QueueIndex);
        Assert.Equal(Songs[2].Id, QueueIds[0]);
        Assert.Equal(Songs.Select(s => s.Id).Order(), QueueIds.Order());
        Assert.NotEqual([1L, 2, 4, 5], QueueIds.Skip(1)); // seeded Random actually shuffles
        Assert.Empty(_audio.Calls); // the song keeps playing

        _player.Next();
        var second = _player.Current!.Song;
        _player.Shuffle = false;
        Assert.Equal(Songs.Select(s => s.Id), QueueIds);
        Assert.Equal(second, _player.Current!.Song);
        Assert.Equal(Array.IndexOf(Songs, second), _player.QueueIndex);
    }

    [Fact]
    public void PlayQueueWhileShuffledStartsWithTheChosenSong()
    {
        _player.Shuffle = true;
        _player.PlayQueue(Songs, 3);
        Assert.Equal(Songs[3], _player.Current!.Song);
        Assert.Equal(Songs[3].Id, QueueIds[0]);
        Assert.Equal(5, QueueIds.Distinct().Count());
    }

    [Fact]
    public void PlayNextWhileShuffledLandsAfterTheCurrentSongInBothOrders()
    {
        _player.PlayQueue(Songs[..4], 1);
        _player.Shuffle = true;
        _player.PlayNext(Songs[4]);
        Assert.Equal(Songs[4].Id, QueueIds[1]);
        _player.Shuffle = false;
        Assert.Equal([1L, 2, 5, 3, 4], QueueIds);
    }

    [Fact]
    public void TheSameSongTwiceInTheQueueIsTwoEntries()
    {
        _player.PlayQueue([Songs[0], Songs[1], Songs[0]], 2);
        Assert.Equal(2, _player.QueueIndex);
        _player.Shuffle = true;
        _player.Shuffle = false;
        Assert.Equal(2, _player.QueueIndex);
    }

    [Fact]
    public void RepeatOffAdvancesWhenASongEndsAndStopsAfterTheLast()
    {
        _player.PlayQueue(Songs, 3);
        _audio.RaiseEnded();
        Assert.Equal(Songs[4], _player.Current!.Song);
        Assert.True(_player.Current.IsPlaying);
        _audio.RaiseEnded();
        Assert.Equal(Songs[4], _player.Current!.Song);
        Assert.False(_player.Current.IsPlaying);
        Assert.False(_media.Last!.IsPlaying);
    }

    [Fact]
    public void TheLastSongEndingWithRepeatOffPausesTheOutputBeforeRewinding()
    {
        _player.PlayQueue(Songs, 4);
        _audio.ClearCalls();
        _audio.RaiseEnded();
        Assert.Equal(["pause", "seek:0"], _audio.Calls); // a flushing seek on a playing pipeline restarts the sound
        Assert.False(_audio.Playing);
        Assert.False(_player.Current!.IsPlaying);
    }

    [Fact]
    public void RepeatAllWrapsToTheFirstSong()
    {
        _player.Repeat = RepeatMode.All;
        _player.PlayQueue(Songs, 4);
        _audio.RaiseEnded();
        Assert.Equal(Songs[0], _player.Current!.Song);
        Assert.True(_player.Current.IsPlaying);
    }

    [Fact]
    public void RepeatOneReplaysTheSameSong()
    {
        _player.Repeat = RepeatMode.One;
        _player.PlayQueue(Songs, 1);
        _audio.ClearCalls();
        _audio.RaiseEnded();
        Assert.Equal(Songs[1], _player.Current!.Song);
        Assert.Equal(["seek:0", "play"], _audio.Calls);
        _player.Next(); // a button press still moves on
        Assert.Equal(Songs[2], _player.Current!.Song);
    }

    [Fact]
    public void AnEndOfTheSongBeforeNextThatArrivesLateIsIgnored()
    {
        _player.PlayQueue(Songs, 0);
        var previous = _audio.Source;
        _player.Next(); // the user presses Next just as song 1 reaches its end

        _audio.RaiseEnded(previous); // that end, delivered after Next

        Assert.Equal(Songs[1], _player.Current!.Song);
        Assert.True(_player.Current.IsPlaying);
        _audio.RaiseEnded(); // song 2's own end still moves on
        Assert.Equal(Songs[2], _player.Current!.Song);
    }

    [Fact]
    public void AFailureOfThePreviousSongThatArrivesLateIsIgnored()
    {
        var errors = new List<string>();
        _player.Error += (_, e) => errors.Add(e);
        _player.PlayQueue(Songs, 0);
        var previous = _audio.Source;
        _player.PlayAt(3);

        _audio.RaiseFailed(previous, "Internal data stream error.");

        Assert.Equal(Songs[3], _player.Current!.Song);
        Assert.True(_player.Current.IsPlaying);
        Assert.Empty(errors);
        Assert.Null(_player.LastError);
    }

    [Fact]
    public void AFailedSongIsSkippedAndTheErrorSurfaced()
    {
        var errors = new List<string>();
        _player.Error += (_, e) => errors.Add(e);
        _player.PlayQueue(Songs, 0);
        _audio.RaiseFailed("Can't play this song.");
        Assert.Equal(["Can't play this song."], errors);
        Assert.Equal("Can't play this song.", _player.LastError);
        Assert.Equal(Songs[1], _player.Current!.Song);
        Assert.True(_player.Current.IsPlaying);

        _player.PlayAt(3); // the user starting something new clears it
        Assert.Null(_player.LastError);
    }

    [Fact]
    public void AMissingFileIsAFailureToo()
    {
        _audio.Broken.Add(Songs[0].LocalPath);
        _player.PlayQueue(Songs, 0);
        Assert.Equal(Songs[1], _player.Current!.Song);
        Assert.Contains("missing", _player.LastError);
    }

    [Fact]
    public void WhenEverySongFailsThePlayerStopsInsteadOfLooping()
    {
        foreach (var s in Songs) _audio.Broken.Add(s.LocalPath);
        _player.Repeat = RepeatMode.All;
        _player.PlayQueue(Songs, 0);
        Assert.False(_player.Current?.IsPlaying ?? false);
        Assert.Equal(5, _audio.Opened.Count);
        Assert.NotNull(_player.LastError);
    }

    [Fact]
    public void FailingOnTheLastSongWithRepeatOffStops()
    {
        _player.PlayQueue(Songs, 4);
        _audio.RaiseFailed("bad file");
        Assert.False(_player.Current!.IsPlaying);
        Assert.Single(_audio.Opened);
    }

    [Fact]
    public void PlayAfterTheLastSongFailedOpensItAgain()
    {
        _player.PlayQueue(Songs, 4);
        _audio.RaiseFailed("Internal data stream error."); // the output has dropped the file
        Assert.False(_player.Current!.IsPlaying);
        _audio.ClearCalls();

        _player.Play();

        Assert.Equal(["open:/music/vid5.m4a", "play"], _audio.Calls);
        Assert.True(_audio.Playing);
        Assert.True(_player.Current!.IsPlaying);
    }

    [Fact]
    public void PlayAfterEverySongFailedToOpenTriesAgain()
    {
        _audio.Broken.Add(Songs[0].LocalPath);
        _player.PlayQueue([Songs[0]], 0);
        Assert.False(_player.Current!.IsPlaying);
        _audio.Broken.Clear(); // e.g. the file is back
        _audio.ClearCalls();

        _player.TogglePlayPause();

        Assert.Equal(["open:/music/vid1.m4a", "play"], _audio.Calls);
        Assert.True(_player.Current!.IsPlaying);
    }

    [Fact]
    public void PlayPauseToggleAndSeek()
    {
        _player.PlayQueue(Songs, 0);
        _player.TogglePlayPause();
        Assert.False(_player.Current!.IsPlaying);
        Assert.False(_audio.Playing);
        Assert.False(_media.Last!.IsPlaying);
        _player.TogglePlayPause();
        Assert.True(_player.Current!.IsPlaying);
        _player.Pause();
        _player.Play();
        Assert.True(_audio.Playing);
        _player.Seek(TimeSpan.FromSeconds(42));
        Assert.Equal(TimeSpan.FromSeconds(42), _player.Current!.Position);
    }

    [Fact]
    public void PlayWithNothingLoadedDoesNothing()
    {
        _player.Play();
        _player.TogglePlayPause();
        _player.Next();
        _player.Previous();
        Assert.Empty(_audio.Calls);
        Assert.Null(_player.Current);
    }

    [Fact]
    public void StopClearsTheQueueAndTheMediaControls()
    {
        _player.PlayQueue(Songs, 0);
        _player.Stop();
        Assert.Null(_player.Current);
        Assert.Empty(_player.Queue);
        Assert.Equal(-1, _player.QueueIndex);
        Assert.False(_audio.Playing);
        Assert.Null(_media.Last);
        Assert.NotEmpty(_media.Updates);
    }

    [Theory]
    [InlineData(MediaButton.Pause, false)]
    [InlineData(MediaButton.PlayPause, false)]
    public void MediaButtonsDriveThePlayer(MediaButton button, bool playingAfter)
    {
        _player.PlayQueue(Songs, 1);
        _media.Press(button);
        Assert.Equal(playingAfter, _player.Current!.IsPlaying);
    }

    [Fact]
    public void MediaButtonsPlayNextPreviousAndStop()
    {
        _player.PlayQueue(Songs, 1);
        _player.Pause();
        _media.Press(MediaButton.Play);
        Assert.True(_player.Current!.IsPlaying);
        _media.Press(MediaButton.Next);
        Assert.Equal(Songs[2], _player.Current!.Song);
        _media.Press(MediaButton.Previous);
        Assert.Equal(Songs[1], _player.Current!.Song);
        _media.Press(MediaButton.Stop);
        Assert.Null(_player.Current);
    }

    [Fact]
    public void EveryChangeUpdatesTheMediaControls()
    {
        _player.PlayQueue(Songs, 0);
        var before = _media.Updates.Count;
        _player.Pause();
        _player.Next();
        _player.Seek(TimeSpan.FromSeconds(5));
        _player.Shuffle = true;
        _player.Repeat = RepeatMode.All;
        Assert.True(_media.Updates.Count >= before + 5);
    }

    [Fact]
    public void VolumeIsClampedAppliedAndSaved()
    {
        var clock = new FakeTimeProvider();
        var settings = new FakeSettingsStore();
        var audio = new FakeAudioOutput();
        using var p = new PlaybackController(audio, new FakeMediaControls(), settings, new Random(1), clock);
        p.Volume = 1.7;
        Assert.Equal(1.0, audio.Volume);
        p.Volume = -1;
        Assert.Equal(0.0, p.Volume);
        p.Volume = 0.25;
        Assert.Equal(0.25, audio.Volume);
        clock.Advance(PlaybackController.VolumeSaveDelay);
        Assert.Equal(0.25, settings.Current.Volume);
    }

    [Fact]
    public void DraggingTheVolumeSliderSavesOnceAfterItStops()
    {
        var clock = new FakeTimeProvider();
        var settings = new FakeSettingsStore();
        var audio = new FakeAudioOutput();
        var changes = 0;
        using var p = new PlaybackController(audio, new FakeMediaControls(), settings, new Random(1), clock);
        p.Changed += (_, _) => changes++;

        for (var i = 1; i <= 20; i++)
        {
            p.Volume = i / 20.0 * 0.6; // one slider tick each
            clock.Advance(TimeSpan.FromMilliseconds(30));
            Assert.Equal(i / 20.0 * 0.6, audio.Volume, 6); // heard at once
        }
        Assert.Equal(20, changes);
        Assert.Equal(0, settings.Updates); // no disk write per tick

        clock.Advance(PlaybackController.VolumeSaveDelay - TimeSpan.FromMilliseconds(31));
        Assert.Equal(0, settings.Updates);
        clock.Advance(TimeSpan.FromMilliseconds(1));
        Assert.Equal(1, settings.Updates);
        Assert.Equal(0.6, settings.Current.Volume, 6);
    }

    [Fact]
    public void DisposeSavesAVolumeChangeThatIsStillWaiting()
    {
        var clock = new FakeTimeProvider();
        var settings = new FakeSettingsStore();
        var p = new PlaybackController(new FakeAudioOutput(), new FakeMediaControls(), settings, new Random(1), clock);
        p.Volume = 0.4;
        p.Dispose();
        Assert.Equal(0.4, settings.Current.Volume);
        clock.Advance(TimeSpan.FromSeconds(5));
        Assert.Equal(1, settings.Updates);
    }

    [Fact]
    public void ShuffleAndRepeatAreSaved()
    {
        _player.Shuffle = true;
        _player.Repeat = RepeatMode.One;
        Assert.True(_settings.Current.Shuffle);
        Assert.Equal(RepeatMode.One, _settings.Current.Repeat);
    }

    [Fact]
    public void DisposeStopsListening()
    {
        _player.PlayQueue(Songs, 0);
        _player.Dispose();
        Assert.False(_audio.HasListeners);
        Assert.False(_media.HasListeners);
    }

    [Fact]
    public async Task IsSafeToDriveFromManyThreads()
    {
        _player.PlayQueue(Songs, 0);
        var tasks = Enumerable.Range(0, 8).Select(t => Task.Run(() =>
        {
            for (var i = 0; i < 300; i++)
            {
                switch ((i + t) % 9)
                {
                    case 0: _player.Next(); break;
                    case 1: _player.Previous(); break;
                    case 2: _player.AddToQueue(Songs[i % 5]); break;
                    case 3: _player.Shuffle = !_player.Shuffle; break;
                    case 4: _audio.RaiseEnded(); break;
                    case 5: _player.PlayNext(Songs[t % 5]); break;
                    case 6: _ = _player.Queue.Count + _player.QueueIndex; break;
                    case 7: _player.TogglePlayPause(); break;
                    default: _ = _player.Current; break;
                }
            }
        })).ToArray();
        await Task.WhenAll(tasks).WaitAsync(TimeSpan.FromSeconds(30));
        Assert.InRange(_player.QueueIndex, 0, _player.Queue.Count - 1);
        Assert.Equal(_player.Queue[_player.QueueIndex], _player.Current!.Song);
    }
}
