namespace MusicApp.Core.Online;

/// <summary>Finds songs on YouTube (no API key needed).</summary>
public interface IMusicSearch
{
    Task<IReadOnlyList<SearchResult>> SearchAsync(string query, CancellationToken ct = default);
}

/// <param name="Title">The video title as YouTube has it (stored like that, as the old app did).</param>
/// <param name="Artist">The channel name cleaned into an artist ("X - Topic", "XVEVO" -> "X").</param>
public sealed record SearchResult(string VideoId, string Title, string Artist, TimeSpan? Duration, string? ThumbnailUrl)
{
    /// <summary>The title to show: artist prefix and "(Official Video)" noise removed.</summary>
    public string DisplayTitle => SongTitles.Clean(Title, Artist);
}
