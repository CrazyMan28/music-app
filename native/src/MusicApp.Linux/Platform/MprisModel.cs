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

    public static IReadOnlyDictionary<string, object> Metadata(NowPlaying? now)
    {
        if (now is null) return new Dictionary<string, object> { ["mpris:trackid"] = new MprisObjectPath(NoTrack) };
        var song = now.Song;
        var length = now.Duration > TimeSpan.Zero ? now.Duration : TimeSpan.FromMilliseconds(song.DurationMs);
        var m = new Dictionary<string, object>
        {
            ["mpris:trackid"] = new MprisObjectPath($"/io/github/crazyman28/MusicApp/track/{song.Id}"),
            ["xesam:title"] = song.Title,
            ["xesam:artist"] = new[] { song.Artist },
            ["mpris:length"] = (long)(length.TotalMilliseconds * 1000),
            ["xesam:url"] = new Uri(song.LocalPath).AbsoluteUri,
        };
        if (!string.IsNullOrEmpty(song.ThumbnailUrl)) m["mpris:artUrl"] = song.ThumbnailUrl;
        return m;
    }
}
