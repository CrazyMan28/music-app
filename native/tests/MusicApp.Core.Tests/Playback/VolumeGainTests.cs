using MusicApp.Core.Library;
using MusicApp.Core.Playback;
using MusicApp.Core.Settings;
using MusicApp.Core.Tests.Fakes;
using MusicApp.Core.Tests.Support;

namespace MusicApp.Core.Tests.Playback;

/// <summary>
/// The output volume is the user's volume times two gains that are never saved: the song's loudness
/// correction (ReplayGain tags, when "Normalize volume" is on) and a fade (sleep timer, crossfade).
/// </summary>
public sealed class VolumeGainTests
{
    private static Song S(int i) => new(i, $"Song {i}", "Artist", $"vid{i}", $"/music/vid{i}.m4a", 180_000, DateTimeOffset.UnixEpoch, null);

    private readonly FakeAudioOutput _audio = new();
    private readonly FakeLoudnessAnalyzer _loudness = new();
    private FakeSettingsStore _settings = new(new AppSettings { Volume = 0.8 });

    private PlaybackController Player(AppSettings? s = null)
    {
        if (s is not null) _settings = new FakeSettingsStore(s);
        return new PlaybackController(_audio, new FakeMediaControls(), _settings, new Random(1), loudness: _loudness);
    }

    [Fact]
    public void NormalizeVolumeIsOnByDefault() => Assert.True(new AppSettings().NormalizeVolume);

    [Fact]
    public void FadeGainScalesTheOutputButNotTheUsersVolume()
    {
        using var p = Player();
        p.PlayQueue([S(1)], 0);
        var saves = _settings.Updates;
        p.FadeGain = 0.5;
        Assert.Equal(0.4, _audio.Volume, 6);
        Assert.Equal(0.8, p.Volume, 6);
        Assert.Equal(saves, _settings.Updates);
        p.FadeGain = 7; // clamped
        Assert.Equal(1.0, p.FadeGain);
        Assert.Equal(0.8, _audio.Volume, 6);
        p.Volume = 0.5;
        p.FadeGain = 0.5;
        Assert.Equal(0.25, _audio.Volume, 6);
    }

    [Fact]
    public void ATaggedSongIsPlayedAtItsReplayGain()
    {
        _loudness.GainDb["/music/vid1.m4a"] = -6.0;
        using var p = Player();
        p.PlayQueue([S(1), S(2)], 0);
        Assert.Equal(0.8 * Math.Pow(10, -6.0 / 20), _audio.Volume, 6);
        p.Next(); // untagged: no correction
        Assert.Equal(0.8, _audio.Volume, 6);
    }

    [Fact]
    public void ABoostNeverGoesPastFullVolume()
    {
        _loudness.GainDb["/music/vid1.m4a"] = 9.0;
        using var p = Player();
        p.PlayQueue([S(1)], 0);
        Assert.Equal(1.0, _audio.Volume, 6);
        p.Volume = 0.2;
        Assert.Equal(0.2 * Math.Pow(10, 9.0 / 20), _audio.Volume, 6);
    }

    [Fact]
    public void NormalizationOffIgnoresTheTags()
    {
        _loudness.GainDb["/music/vid1.m4a"] = -6.0;
        using var p = Player(new AppSettings { Volume = 0.8, NormalizeVolume = false });
        p.PlayQueue([S(1)], 0);
        Assert.Equal(0.8, _audio.Volume, 6);
    }

    [Fact]
    public void TurningNormalizationOnOrOffAppliesToTheSongPlayingNow()
    {
        _loudness.GainDb["/music/vid1.m4a"] = -6.0;
        using var p = Player();
        p.PlayQueue([S(1)], 0);
        _settings.Update(s => s with { NormalizeVolume = false });
        Assert.Equal(0.8, _audio.Volume, 6);
        _settings.Update(s => s with { NormalizeVolume = true });
        Assert.Equal(0.8 * Math.Pow(10, -6.0 / 20), _audio.Volume, 6);
    }

    [Fact]
    public void EachFileIsReadOnceAndAnUnreadableOneIsPlayedAsIs()
    {
        _loudness.Throws.Add("/music/vid2.m4a");
        using var p = Player();
        p.PlayQueue([S(1), S(2)], 0);
        p.Next();
        Assert.Equal(0.8, _audio.Volume, 6);
        p.Next();
        p.Next();
        Assert.Equal(2, _loudness.Calls);
    }

    [Fact]
    public void ASongWhoseTagsThrowAnythingIsStillPlayedAtItsOwnVolume()
    {
        _loudness.Throws.Add("/music/vid1.m4a");
        _loudness.ThrowWith = () => new IndexOutOfRangeException("damaged tag frame");
        using var p = Player();
        var errors = new List<string>();
        p.Error += (_, e) => errors.Add(e);
        p.PlayQueue([S(1), S(2)], 0);
        Assert.Equal(S(1), p.Current!.Song);
        Assert.True(p.Current.IsPlaying);
        Assert.Empty(errors);
        Assert.Equal(0.8, _audio.Volume, 6);
    }

    [Fact]
    public void RestoringASongWhoseTagsThrowStillLoadsIt()
    {
        _loudness.Throws.Add("/music/vid1.m4a");
        _loudness.ThrowWith = () => new IndexOutOfRangeException("damaged tag frame");
        using var p = Player();
        Assert.True(p.Restore(new PlaybackSnapshot([1], [0], false, 0, 10_000), new Dictionary<long, Song> { [1] = S(1) }));
        Assert.Equal(S(1), p.Current!.Song);
    }

    [Fact]
    public void TurningNormalizationOnForASongWhoseTagsThrowDoesNotThrow()
    {
        _loudness.Throws.Add("/music/vid1.m4a");
        _loudness.ThrowWith = () => new NullReferenceException("TagLib bug");
        using var p = Player(new AppSettings { Volume = 0.8, NormalizeVolume = false });
        p.PlayQueue([S(1)], 0);
        _settings.Update(s => s with { NormalizeVolume = true });
        Assert.Equal(0.8, _audio.Volume, 6);
    }

    [Fact]
    public void ReplayGainTagsAreReadFromTheFile()
    {
        using var dir = new TempDirectory();
        var tagged = Path.Combine(dir.Path, "tagged.wav");
        var plain = Path.Combine(dir.Path, "plain.wav");
        TestAudio.WriteSilentWav(tagged);
        TestAudio.WriteSilentWav(plain);
        using (var f = TagLib.File.Create(tagged))
        {
            f.GetTag(TagLib.TagTypes.Id3v2, true).ReplayGainTrackGain = -7.25;
            f.Save();
        }
        var reader = new ReplayGainTagReader();
        Assert.Equal(-7.25, reader.TrackGainDb(tagged)!.Value, 2);
        Assert.Null(reader.TrackGainDb(plain));
        Assert.Null(reader.TrackGainDb(Path.Combine(dir.Path, "missing.m4a")));
    }
}
