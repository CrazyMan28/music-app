using MusicApp.Core.Library;

namespace MusicApp.Core.Playback;

public enum RepeatMode { Off, All, One }

/// <summary>What the player is doing, for the player bar and the media controls.</summary>
public sealed record NowPlaying(Song Song, bool IsPlaying, TimeSpan Position, TimeSpan Duration)
{
    /// <summary>The song's cover (a YouTube thumbnail URL), or null; for SMTC/MPRIS, the mini player and Discord.</summary>
    public string? ArtworkUrl => string.IsNullOrWhiteSpace(Song.ThumbnailUrl) ? null : Song.ThumbnailUrl.Trim();
}
