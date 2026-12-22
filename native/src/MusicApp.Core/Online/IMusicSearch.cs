namespace MusicApp.Core.Online;

/// <summary>Finds songs on YouTube (no API key needed).</summary>
public interface IMusicSearch
{
    Task<IReadOnlyList<SearchResult>> SearchAsync(string query, CancellationToken ct = default);
}

public sealed record SearchResult(string VideoId, string Title, string Artist, TimeSpan? Duration, string? ThumbnailUrl);
