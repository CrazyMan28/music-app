namespace MusicApp.Core.Library;

/// <summary>A downloaded song. Mirrors the <c>songs</c> table that the old PC app and the phone use.</summary>
/// <param name="LocalPath">Absolute path of the audio file on this computer.</param>
/// <param name="SourceVideoId">The YouTube video id it was downloaded from (unique per song).</param>
public sealed record Song(
    long Id,
    string Title,
    string Artist,
    string SourceVideoId,
    string LocalPath,
    long DurationMs,
    DateTimeOffset AddedAt,
    string? ThumbnailUrl);

/// <summary>A playlist. The one named <see cref="Playlist.LikedName"/> is "Liked Songs".</summary>
public sealed record Playlist(long Id, string Name, DateTimeOffset CreatedAt, int SongCount)
{
    public const string LikedName = "Liked Songs";
    public bool IsLiked => Name == LikedName;
}
