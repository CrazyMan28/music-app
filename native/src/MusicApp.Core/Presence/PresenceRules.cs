using MusicApp.Core.Online;
using MusicApp.Core.Playback;

namespace MusicApp.Core.Presence;

/// <summary>
/// Turns the player's state into what Discord should show. Pure. Ported from
/// shared/src/commonMain/.../presence/PresenceMapper.kt.
/// </summary>
public static class PresenceMapper
{
    /// <summary>Discord rejects details/state outside 2..128 characters.</summary>
    private const int MinText = 2;
    private const int MaxText = 128;

    /// <summary>Discord accepts external image URLs up to this length for the large image.</summary>
    private const int MaxImageUrl = 300;

    /// <summary>Null when nothing is loaded (stopped or never started).</summary>
    public static ListeningActivity? Map(NowPlaying? state, DateTimeOffset now)
    {
        if (state is null) return null;
        var song = state.Song;
        var title = SongTitles.Clean(song.Title, song.Artist);
        if (string.IsNullOrWhiteSpace(title)) title = song.Title;
        if (string.IsNullOrWhiteSpace(title)) title = "Unknown song";
        var artist = string.IsNullOrWhiteSpace(song.Artist) ? "Unknown artist" : song.Artist.Trim();
        var paused = !state.IsPlaying;
        var position = state.Position < TimeSpan.Zero ? TimeSpan.Zero : state.Position;
        var started = paused ? now : now - position;
        DateTimeOffset? ends = paused || state.Duration <= TimeSpan.Zero ? null : started + state.Duration;
        var art = song.ThumbnailUrl?.Trim();
        var activity = new ListeningActivity(
            Fit(title),
            Fit(paused ? $"Paused · {artist}" : $"by {artist}"),
            art is not null && art.StartsWith("https://", StringComparison.Ordinal) && art.Length <= MaxImageUrl ? art : null,
            started,
            ends,
            paused,
            song.Id);
        return activity with { ListenUrl = ListenUrl(song.SourceVideoId) };
    }

    /// <summary>The song on YouTube Music, when <paramref name="videoId"/> is a YouTube video id (11 URL-safe characters; imported files have none).</summary>
    public static string? ListenUrl(string? videoId)
    {
        var id = videoId?.Trim();
        if (id is not { Length: 11 }) return null;
        foreach (var c in id)
        {
            if (!(char.IsAsciiLetterOrDigit(c) || c is '-' or '_')) return null;
        }
        return "https://music.youtube.com/watch?v=" + id;
    }

    private static string Fit(string text)
    {
        var trimmed = text.Trim();
        var padded = trimmed.Length < MinText ? $"{trimmed} ♪" : trimmed;
        return padded.Length <= MaxText ? padded : padded[..(MaxText - 1)].TrimEnd() + "…";
    }
}

/// <summary>What to do next so Discord matches what is playing.</summary>
public abstract record PresenceAction
{
    public sealed record Show(ListeningActivity Activity) : PresenceAction;
    public sealed record Clear : PresenceAction;
    public sealed record Nothing : PresenceAction;
}

/// <summary>
/// Decides when Discord needs an update. Discord rate-limits presence updates and the player's position
/// moves constantly, so the elapsed bar is driven by start/end timestamps and only re-sent when it would be
/// visibly wrong: another song, play/pause, new title or art, or a seek (the start moved by more than the
/// tolerance). Ported from <c>PresenceDecider</c> in PresenceMapper.kt. Not thread-safe; the controller
/// serializes calls.
/// </summary>
public sealed class PresenceDecider(TimeSpan? seekTolerance = null)
{
    private readonly TimeSpan _tolerance = seekTolerance ?? TimeSpan.FromSeconds(2);

    /// <summary>Something may be on Discord that this process didn't put there (a previous run): clear once.</summary>
    private bool _clearedOnce;

    public ListeningActivity? Shown { get; private set; }

    public PresenceAction Next(ListeningActivity? desired)
    {
        if (desired is null) return Shown is null && _clearedOnce ? new PresenceAction.Nothing() : new PresenceAction.Clear();
        if (Shown is { } current && !Differs(current, desired)) return new PresenceAction.Nothing();
        return new PresenceAction.Show(desired);
    }

    public void Applied(PresenceAction action)
    {
        switch (action)
        {
            case PresenceAction.Show show:
                Shown = show.Activity;
                break;
            case PresenceAction.Clear:
                Shown = null;
                _clearedOnce = true;
                break;
        }
    }

    /// <summary>After a reconnect Discord shows nothing; the next state must be sent again.</summary>
    public void Forget()
    {
        Shown = null;
        _clearedOnce = false;
    }

    private bool Differs(ListeningActivity a, ListeningActivity b)
    {
        if (a.TrackKey != b.TrackKey || a.Title != b.Title || a.Artist != b.Artist) return true;
        if (a.ArtworkUrl != b.ArtworkUrl || a.Paused != b.Paused || a.ListenUrl != b.ListenUrl) return true;
        if (a.Paused) return false; // no clock while paused
        if ((a.StartedAt - b.StartedAt).Duration() > _tolerance) return true;
        if (a.EndsAt is null || b.EndsAt is null) return a.EndsAt != b.EndsAt;
        return (a.EndsAt.Value - b.EndsAt.Value).Duration() > _tolerance;
    }
}
