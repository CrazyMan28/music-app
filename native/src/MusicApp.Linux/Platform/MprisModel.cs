using MusicApp.Core.Library;
using MusicApp.Core.Playback;

namespace MusicApp.Linux.Platform;

/// <summary>A D-Bus object path value in MPRIS metadata.</summary>
public readonly record struct MprisObjectPath(string Value);

/// <summary>
/// The MPRIS 2 view of the player, as plain values (string, string[], long, <see cref="MprisObjectPath"/>).
/// See https://specifications.freedesktop.org/mpris-spec/latest/.
/// </summary>
public static class MprisModel
{
    public const string NoTrack = "/org/mpris/MediaPlayer2/TrackList/NoTrack";

    public static MediaButton? ButtonFor(string member) => member switch
    {
        "Play" => MediaButton.Play,
        "Pause" => MediaButton.Pause,
        "PlayPause" => MediaButton.PlayPause,
        "Next" => MediaButton.Next,
        "Previous" => MediaButton.Previous,
        "Stop" => MediaButton.Stop,
        _ => null,
    };

    public static string PlaybackStatus(NowPlaying? now) =>
        now is null ? "Stopped" : now.IsPlaying ? "Playing" : "Paused";

    public static long PositionMicros(NowPlaying? now) => now is null ? 0 : (long)(now.Position.TotalMilliseconds * 1000);

    public static string TrackId(Song song) => $"/io/github/crazyman28/MusicApp/track/{song.Id}";

    private static TimeSpan Length(NowPlaying now) =>
        now.Duration > TimeSpan.Zero ? now.Duration : TimeSpan.FromMilliseconds(now.Song.DurationMs);

    /// <summary>Where <c>Seek(offset)</c> goes from <paramref name="now"/>'s position: at least 0; null past the end, which the spec says means Next.</summary>
    public static TimeSpan? SeekTarget(NowPlaying? now, long offsetMicros)
    {
        if (now is null) return null;
        var target = now.Position + TimeSpan.FromTicks(offsetMicros * 10);
        if (target < TimeSpan.Zero) return TimeSpan.Zero;
        var length = Length(now);
        return length > TimeSpan.Zero && target >= length ? null : target;
    }

    /// <summary>Where <c>SetPosition(track, position)</c> goes; null (ignored, as the spec says) for another track or a position outside the song.</summary>
    public static TimeSpan? SetPositionTarget(NowPlaying? now, string trackId, long positionMicros)
    {
        if (now is null || trackId != TrackId(now.Song) || positionMicros < 0) return null;
        var target = TimeSpan.FromTicks(positionMicros * 10);
        var length = Length(now);
        return length > TimeSpan.Zero && target > length ? null : target;
    }

    public static string LoopStatus(RepeatMode repeat) => repeat switch
    {
        RepeatMode.All => "Playlist",
        RepeatMode.One => "Track",
        _ => "None",
    };

    public static RepeatMode? RepeatFor(string loopStatus) => loopStatus switch
    {
        "None" => RepeatMode.Off,
        "Playlist" => RepeatMode.All,
        "Track" => RepeatMode.One,
        _ => null,
    };

    /// <param name="now">What plays.</param>
    /// <param name="artFile">The cover already downloaded (desktops show a local file at once); otherwise its URL.</param>
    public static IReadOnlyDictionary<string, object> Metadata(NowPlaying? now, string? artFile = null)
    {
        if (now is null) return new Dictionary<string, object> { ["mpris:trackid"] = new MprisObjectPath(NoTrack) };
        var song = now.Song;
        var length = Length(now);
        var m = new Dictionary<string, object>
        {
            ["mpris:trackid"] = new MprisObjectPath(TrackId(song)),
            ["xesam:title"] = song.Title,
            ["xesam:artist"] = new[] { song.Artist },
            ["mpris:length"] = (long)(length.TotalMilliseconds * 1000),
            ["xesam:url"] = new Uri(Path.GetFullPath(song.LocalPath)).AbsoluteUri,
        };
        if (artFile is not null) m["mpris:artUrl"] = new Uri(artFile).AbsoluteUri;
        else if (now.ArtworkUrl is { } art) m["mpris:artUrl"] = art;
        return m;
    }
}
