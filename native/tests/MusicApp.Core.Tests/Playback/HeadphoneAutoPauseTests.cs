using Microsoft.Extensions.Time.Testing;
using MusicApp.Core.Library;
using MusicApp.Core.Playback;
using MusicApp.Core.Settings;
using MusicApp.Core.Tests.Fakes;

namespace MusicApp.Core.Tests.Playback;

/// <summary>
/// Headphones unplugged or Bluetooth gone: pause, never blast the song out of the speakers. Optionally
/// play on when they come back soon after, but only if it was this that paused.
/// </summary>
public sealed class HeadphoneAutoPauseTests : IDisposable
{
    private static readonly Song Song = new(1, "Song", "Artist", "vid1", "/music/vid1.m4a", 180_000, DateTimeOffset.UnixEpoch, null);

    private readonly FakeTimeProvider _time = new(DateTimeOffset.UnixEpoch);
    private readonly FakeAudioDeviceMonitor _devices = new(AudioOutputKind.Headphones);
    private readonly FakeSettingsStore _settings = new();
    private readonly PlaybackController _player;
    private readonly HeadphoneAutoPause _guard;

    public HeadphoneAutoPauseTests()
    {
        _player = new PlaybackController(new FakeAudioOutput(), new FakeMediaControls(), _settings, new Random(1), _time);
        _guard = new HeadphoneAutoPause(_player, _devices, _settings, _time);
        _player.PlayQueue([Song], 0);
    }

    public void Dispose()
    {
        _guard.Dispose();
        _player.Dispose();
    }

    private bool Playing => _player.Current!.IsPlaying;

    [Fact]
    public void DefaultsArePauseOnAndResumeOff()
    {
        var s = new AppSettings();
        Assert.True(s.PauseWhenHeadphonesUnplugged);
        Assert.False(s.ResumeWhenHeadphonesReconnect);
        Assert.Equal(30, s.ResumeWhenHeadphonesReconnectSeconds);
    }

    [Fact]
    public void UnpluggingTheHeadphonesPauses()
    {
        _devices.Unplug();
        Assert.False(Playing);
        Assert.True(_guard.AutoPaused);
    }

    [Fact]
    public void SwitchingFromBluetoothToSpeakersPauses()
    {
        _devices.SwitchTo(AudioOutputKind.Bluetooth);
        Assert.True(Playing); // headphones to Bluetooth: still private
        _devices.SwitchTo(AudioOutputKind.Speakers);
        Assert.False(Playing);
    }

    [Fact]
    public void SwitchingFromSpeakersToHeadphonesOrBetweenSpeakersDoesNothing()
    {
        _devices.SwitchTo(AudioOutputKind.Speakers); // paused by the switch
        _player.Play();
        _devices.SwitchTo(AudioOutputKind.Other);
        Assert.True(Playing);
        _devices.SwitchTo(AudioOutputKind.Headphones);
        Assert.True(Playing);
        Assert.False(_guard.AutoPaused);
    }

    [Fact]
    public void TheActiveSpeakerOutputDisappearingPausesToo()
    {
        var devices = new FakeAudioDeviceMonitor(AudioOutputKind.Other); // e.g. an HDMI monitor
        using var guard = new HeadphoneAutoPause(_player, devices, _settings, _time);
        devices.Unplug(AudioOutputKind.Speakers);
        Assert.False(Playing);
    }

    [Fact]
    public void NothingHappensWhenTheSettingIsOff()
    {
        _settings.Update(s => s with { PauseWhenHeadphonesUnplugged = false });
        _devices.Unplug();
        Assert.True(Playing);
    }

    [Fact]
    public void AlreadyPausedStaysPausedAndIsNotAutoPaused()
    {
        _player.Pause();
        _devices.Unplug();
        Assert.False(_guard.AutoPaused);
        _settings.Update(s => s with { ResumeWhenHeadphonesReconnect = true });
        _devices.SwitchTo(AudioOutputKind.Headphones);
        Assert.False(Playing); // it wasn't us who paused: don't start playing
    }

    [Fact]
    public void ByDefaultReconnectingDoesNotResume()
    {
        _devices.Unplug();
        _devices.SwitchTo(AudioOutputKind.Headphones);
        Assert.False(Playing);
    }

    [Fact]
    public void WithResumeOnReconnectingSoonAfterPlaysOn()
    {
        _settings.Update(s => s with { ResumeWhenHeadphonesReconnect = true });
        _devices.Unplug();
        _time.Advance(TimeSpan.FromSeconds(20));
        _devices.SwitchTo(AudioOutputKind.Bluetooth);
        Assert.True(Playing);
        Assert.False(_guard.AutoPaused);
    }

    [Fact]
    public void ReconnectingTooLateDoesNotResume()
    {
        _settings.Update(s => s with { ResumeWhenHeadphonesReconnect = true, ResumeWhenHeadphonesReconnectSeconds = 10 });
        _devices.Unplug();
        _time.Advance(TimeSpan.FromSeconds(11));
        _devices.SwitchTo(AudioOutputKind.Headphones);
        Assert.False(Playing);
    }

    [Fact]
    public void NeverResumesIntoSpeakers()
    {
        _settings.Update(s => s with { ResumeWhenHeadphonesReconnect = true });
        _devices.Unplug();
        _devices.SwitchTo(AudioOutputKind.Other);
        _devices.SwitchTo(AudioOutputKind.Speakers);
        Assert.False(Playing);
    }

    [Fact]
    public void PressingPlayInBetweenCancelsTheAutoResume()
    {
        _settings.Update(s => s with { ResumeWhenHeadphonesReconnect = true });
        _devices.Unplug();
        _player.Play(); // the user wants it on the speakers
        Assert.False(_guard.AutoPaused);
        _player.Pause();
        _devices.SwitchTo(AudioOutputKind.Headphones);
        Assert.False(Playing);
    }

    [Fact]
    public void DisposeStopsListening()
    {
        _guard.Dispose();
        Assert.False(_devices.HasListeners);
    }
}
