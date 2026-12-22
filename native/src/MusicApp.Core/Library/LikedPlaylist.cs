namespace MusicApp.Core.Library;

/// <summary>
/// Remembers which playlist is "Liked Songs". The old app kept this id outside the database
/// (AppPreferences.likedPlaylistId, key <c>liked_playlist_id</c>), not in a column, so the store
/// asks for it here.
/// </summary>
public interface ILikedPlaylistPreference
{
    long? LikedPlaylistId { get; set; }
}

/// <summary>Keeps the id in memory only (tests, or until a persistent preference is wired).</summary>
public sealed class InMemoryLikedPlaylist : ILikedPlaylistPreference
{
    public long? LikedPlaylistId { get; set; }
}
