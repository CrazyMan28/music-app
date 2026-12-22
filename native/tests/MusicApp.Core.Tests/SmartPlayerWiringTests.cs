using MusicApp.Core.Playback;
using MusicApp.Core.Tests.Fakes;
using MusicApp.Core.Tests.Support;

namespace MusicApp.Core.Tests;

/// <summary>CoreServices wires the smart-player parts: resume, sleep timer, shortcuts, headphones, normalization.</summary>
public sealed class SmartPlayerWiringTests
{
    private static CoreServicesOptions Offline(IAudioDeviceMonitor? devices = null) => new()
    {
        Discord = new FakeDiscordPresence(),
        YouTube = new FakeYouTubeClient(),
        LegacyLikedPlaylistId = () => null,
        LegacySyncPreferences = _ => null,
        AudioDevices = devices,
    };

    private static global::MusicApp.Core.Platform.AppPaths WithOneSong(TempDirectory temp)
    {
        var paths = new global::MusicApp.Core.Platform.AppPaths(temp.Path);
        Directory.CreateDirectory(paths.MusicDirectory);
        TestAudio.WriteSilentWav(Path.Combine(paths.MusicDirectory, "dQw4w9WgXcQ.wav"));
        TestAudio.WriteSilentWav(Path.Combine(paths.MusicDirectory, "9bZkp7q19f0.wav"));
        return paths;
    }

    [Fact]
    public async Task TheQueueComesBackPausedAfterARestart()
    {
        using var temp = new TempDirectory();
        var paths = WithOneSong(temp);
        var audio = new FakeAudioOutput();
        await using (var core = await CoreServices.CreateAsync(paths, audio, new FakeMediaControls(), Offline()))
        {
            var songs = await core.Library.GetSongsAsync();
            core.Player.PlayQueue(songs, 1);
            audio.Position = TimeSpan.FromSeconds(0.5);
        }
        Assert.True(File.Exists(paths.PlaybackSessionFile));

        var again = new FakeAudioOutput();
        await using var restarted = await CoreServices.CreateAsync(paths, again, new FakeMediaControls(), Offline());
        Assert.NotNull(restarted.Player.Current);
        Assert.False(restarted.Player.Current!.IsPlaying);
        Assert.Equal(1, restarted.Player.QueueIndex);
        Assert.Contains("seek:0.5", again.Calls);
    }

    [Fact]
    public async Task TheSmartPartsAreThere()
    {
        using var temp = new TempDirectory();
        var devices = new FakeAudioDeviceMonitor(AudioOutputKind.Headphones);
        var core = await CoreServices.CreateAsync(WithOneSong(temp), new FakeAudioOutput(), new FakeMediaControls(), Offline(devices));
        var songs = await core.Library.GetSongsAsync();
        core.Player.PlayQueue(songs, 0);

        Assert.True(core.Shortcuts.Execute(ShortcutAction.Next));
        Assert.Equal(1, core.Player.QueueIndex);
        core.SleepTimer.StartEndOfSong();
        Assert.Equal(SleepTimerMode.EndOfSong, core.SleepTimer.Mode);

        devices.Unplug();
        Assert.False(core.Player.Current!.IsPlaying);

        await core.DisposeAsync();
        Assert.False(devices.HasListeners);
        Assert.True(devices.Disposed);
    }

    [Fact]
    public async Task WithoutADeviceMonitorThereIsNoHeadphoneGuard()
    {
        using var temp = new TempDirectory();
        await using var core = await CoreServices.CreateAsync(WithOneSong(temp), new FakeAudioOutput(), new FakeMediaControls(), Offline());
        Assert.Null(core.HeadphoneGuard);
    }
}
