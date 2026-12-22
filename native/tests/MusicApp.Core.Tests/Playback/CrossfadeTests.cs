using MusicApp.Core.Playback;
using MusicApp.Core.Settings;
using MusicApp.Core.Tests.Fakes;

namespace MusicApp.Core.Tests.Playback;

/// <summary>
/// Crossfade needs two songs sounding at once, which one <see cref="IAudioOutput"/> stream can't do: an
/// output that can (two pipelines) implements <see cref="ICrossfadeAudioOutput"/> and gets the setting and
/// the curve from here.
/// </summary>
public sealed class CrossfadeTests
{
    [Fact]
    public void CrossfadeIsOffByDefault() => Assert.Equal(0, new AppSettings().CrossfadeSeconds);

    [Theory]
    [InlineData(-3, 0)]
    [InlineData(0, 0)]
    [InlineData(5, 5)]
    [InlineData(12, 12)]
    [InlineData(40, 12)]
    public void TheLengthIsZeroToTwelveSeconds(int seconds, int expected) =>
        Assert.Equal(TimeSpan.FromSeconds(expected), Crossfade.Length(seconds));

    [Fact]
    public void TheCurveIsEqualPower()
    {
        var length = TimeSpan.FromSeconds(10);
        Assert.Equal((1.0, 0.0), Crossfade.Gains(TimeSpan.FromSeconds(30), length));
        Assert.Equal((1.0, 0.0), Crossfade.Gains(length, length));
        var (outgoing, incoming) = Crossfade.Gains(TimeSpan.FromSeconds(5), length);
        Assert.Equal(Math.Sqrt(0.5), outgoing, 6);
        Assert.Equal(Math.Sqrt(0.5), incoming, 6);
        Assert.Equal(1.0, outgoing * outgoing + incoming * incoming, 6);
        Assert.Equal((0.0, 1.0), Crossfade.Gains(TimeSpan.Zero, length));
        Assert.Equal((0.0, 1.0), Crossfade.Gains(TimeSpan.FromSeconds(-1), length));
        Assert.Equal((1.0, 0.0), Crossfade.Gains(TimeSpan.FromSeconds(1), TimeSpan.Zero)); // off: a plain cut
    }

    [Fact]
    public void ACrossfadingOutputGetsTheSettingAtStartAndWhenItChanges()
    {
        var audio = new FakeCrossfadeAudioOutput();
        var settings = new FakeSettingsStore(new AppSettings { CrossfadeSeconds = 6 });
        using var p = new PlaybackController(audio, new FakeMediaControls(), settings);
        Assert.Equal(TimeSpan.FromSeconds(6), audio.Crossfade);
        settings.Update(s => s with { CrossfadeSeconds = 30 });
        Assert.Equal(TimeSpan.FromSeconds(12), audio.Crossfade);
        settings.Update(s => s with { Volume = 0.1 });
        Assert.Equal(2, audio.CrossfadeSets.Count); // only when it changes
    }
}
