using Microsoft.Extensions.Time.Testing;
using MusicApp.Core.Playback;

namespace MusicApp.Core.Tests.Playback;

/// <summary>
/// Ported from desktopApp/src/jvmTest/.../media/OtherAudioPauseDeciderTest.kt and
/// OtherAudioPauseControllerTest.kt. Each <see cref="Poll"/> is one sample of the audio sessions, as the
/// app's timer would take it every 250 ms; here every 100 ms like the Kotlin tests.
/// </summary>
public class OtherAppPauseDeciderTests
{
    private const int Me = 100;
    private readonly FakeTimeProvider _clock = new(DateTimeOffset.UnixEpoch);
    private readonly OtherAppPauseDecider _d;

    public OtherAppPauseDeciderTests() => _d = new OtherAppPauseDecider(Me, _clock);

    private static AudioSessionSnapshot S(int pid, bool audible = true, string? id = null) => new(id ?? $"session-{pid}", pid, $"app{pid}.exe", audible);

    private bool Poll(long atMs, bool playing, params AudioSessionSnapshot[] sessions) => Poll(atMs, playing, true, sessions);

    private bool Poll(long atMs, bool playing, bool enabled, params AudioSessionSnapshot[] sessions)
    {
        _clock.SetUtcNow(DateTimeOffset.UnixEpoch.AddMilliseconds(atMs));
        return _d.ShouldPause(sessions, playing, enabled);
    }

    /// <summary>Process <paramref name="pid"/> audible every 100 ms over [from, to]; the times a pause was asked.</summary>
    private List<long> Play(int pid, long fromMs, long toMs, bool weArePlaying = true, bool enabled = true)
    {
        var pauses = new List<long>();
        for (var t = fromMs; t <= toMs; t += 100)
        {
            if (Poll(t, weArePlaying, enabled, S(pid))) pauses.Add(t);
        }
        return pauses;
    }

    [Fact]
    public void AnotherAppPlayingForASecondPausesUsOnce()
    {
        Poll(0, playing: true);
        Assert.Equal([6_000L], Play(200, 5_000, 9_000));
    }

    [Fact]
    public void AShortBlipSuchAsANotificationSoundIsIgnored()
    {
        Poll(0, true);
        Assert.Empty(Play(200, 5_000, 5_700));
        Assert.False(Poll(6_000, true, S(200, audible: false)));
    }

    [Fact]
    public void BlipsSeparatedBySilenceNeverAddUpToAPause()
    {
        Poll(0, true);
        Assert.Empty(Play(200, 5_000, 5_500).Concat(Play(200, 6_500, 7_000)).Concat(Play(200, 8_000, 8_500)));
    }

    [Fact]
    public void OurOwnAudioNeverPausesUs()
    {
        Poll(0, true);
        Assert.Empty(Play(Me, 100, 10_000));
    }

    [Fact]
    public void NothingHappensWhileWeAreNotPlaying()
    {
        Assert.Empty(Play(200, 0, 3_000, weArePlaying: false));
        Poll(3_100, true);
        Poll(3_200, false);
        Assert.Empty(Play(300, 3_300, 6_000, weArePlaying: false));
    }

    [Fact]
    public void IfTheOtherAppWasAlreadyPlayingWhenWeStartedWeWin()
    {
        Poll(0, false);
        Poll(100, false, S(200));
        Assert.Empty(Play(200, 500, 10_000)); // the user pressed play in MusicApp over the other app
    }

    [Fact]
    public void ResumingUsWhileTheOtherAppKeepsPlayingDoesNotPauseAgain()
    {
        Poll(0, true);
        Assert.Equal([6_000L], Play(200, 5_000, 6_000));
        Poll(6_100, false, S(200));
        Assert.Empty(Play(200, 6_200, 12_000)); // the user resumes MusicApp
    }

    [Fact]
    public void AShortGapBetweenTheOtherAppsSongsKeepsItOneBurst()
    {
        Poll(0, true);
        Assert.Equal([2_000L], Play(200, 1_000, 2_000));
        Assert.Empty(Play(200, 2_100, 3_000, weArePlaying: false));
        Poll(3_100, true);
        Assert.Empty(Play(200, 3_500, 6_000)); // 500 ms of silence between two songs, then it carries on
    }

    [Fact]
    public void ANewBurstAfterRealSilencePausesUsAgain()
    {
        Poll(0, true);
        Assert.Equal([2_000L], Play(200, 1_000, 2_000));
        Play(200, 2_100, 2_500, weArePlaying: false);
        Poll(4_000, true); // resumed after the other app had gone quiet
        Assert.Equal([11_000L], Play(200, 10_000, 12_000));
    }

    [Fact]
    public void AnAppThatWasAlreadyPlayingWhenWeStartedNeverPausesUsAfterASilence()
    {
        Poll(0, false);
        Play(200, 100, 400, weArePlaying: false);
        var pauses = Play(200, 500, 3_000).Concat(Play(200, 5_000, 10_000)).Concat(Play(200, 12_000, 15_000));
        Assert.Empty(pauses);
    }

    [Fact]
    public void AnAppThatPausedUsAndKeptPlayingWhenWeResumedNeverReArmsAfterASilence()
    {
        Poll(0, true);
        Assert.Equal([2_000L], Play(200, 1_000, 2_000));
        Play(200, 2_100, 2_900, weArePlaying: false);
        Poll(3_000, true, S(200));
        Assert.Empty(Play(200, 5_000, 9_000));
    }

    [Fact]
    public void SessionsThatAppearRightAfterAnOutputDeviceSwitchCountAsAlreadyPlaying()
    {
        Poll(0, true);
        _clock.SetUtcNow(DateTimeOffset.UnixEpoch.AddMilliseconds(4_900));
        _d.OutputDeviceChanged();
        var pauses = new List<long>();
        for (long t = 5_000; t <= 10_000; t += 100)
        {
            if (Poll(t, true, S(200), S(300, audible: t >= 7_500))) pauses.Add(t);
        }
        Assert.Equal([8_500L], pauses); // 200 moved over with the switch; 300 is a real newcomer
    }

    [Fact]
    public void StoppingOurPlaybackForgetsWhichSourcesWerePresent()
    {
        Poll(0, true);
        _d.OutputDeviceChanged();
        Poll(100, true, S(200));
        Poll(1_000, false);
        Poll(2_100, true);
        Assert.Equal([6_000L], Play(200, 5_000, 9_000));
    }

    [Fact]
    public void TurningTheSettingOffStopsAllPausing()
    {
        Poll(0, true, enabled: false);
        Assert.Empty(Play(200, 1_000, 5_000, enabled: false));
    }

    [Fact]
    public void InactiveSamplesAloneNeverPause()
    {
        Poll(0, true);
        for (long t = 1_000; t <= 5_000; t += 100) Assert.False(Poll(t, true, S(200, audible: false)));
    }

    [Fact]
    public void WhatIsAudibleWhenWeFirstLookWasAlreadyThere()
    {
        Assert.Empty(Play(200, 0, 5_000));
    }

    [Fact]
    public void TurningTheSettingOnWhileAnotherAppPlaysDoesNotPauseUs()
    {
        Poll(0, true);
        Assert.Empty(Play(200, 100, 2_000, enabled: false));
        Assert.Empty(Play(200, 2_100, 7_000));
    }

    [Fact]
    public void TheSessionsOfOneProcessAreOneSource()
    {
        Poll(0, true);
        var pauses = new List<long>();
        for (long t = 5_000; t <= 7_000; t += 100)
        {
            // The browser's two tabs take turns being audible: still one app playing all along.
            var even = t / 100 % 2 == 0;
            if (Poll(t, true, S(200, even, "tab-a"), S(200, !even, "tab-b"), S(Me, true, "ours-1"), S(Me, true, "ours-2"))) pauses.Add(t);
        }
        Assert.Equal([6_000L], pauses);
    }

    [Fact]
    public void TheSystemClockConstructorWorks()
    {
        var d = new OtherAppPauseDecider(Environment.ProcessId);
        Assert.False(d.ShouldPause([S(Environment.ProcessId)], true, true));
    }
}
