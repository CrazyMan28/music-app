namespace MusicApp.Core.Online;

/// <summary>
/// The few YouTube calls MusicApp makes, behind an interface so search and download can be tested
/// with fakes. <see cref="YoutubeExplodeClient"/> is the real one.
/// </summary>
public interface IYouTubeClient
{
    /// <summary>Video results for <paramref name="query"/>, one page (batch) at a time, in YouTube's order.</summary>
    IAsyncEnumerable<IReadOnlyList<YouTubeVideo>> SearchVideoPagesAsync(string query, CancellationToken ct = default);

    /// <summary>Every audio-only stream of the video. Throws when YouTube will not serve it.</summary>
    Task<IReadOnlyList<YouTubeAudioStream>> GetAudioStreamsAsync(string videoId, CancellationToken ct = default);
}

/// <summary>One video search result. <paramref name="Author"/> is the channel name as YouTube shows it.</summary>
public sealed record YouTubeVideo(string Id, string Title, string Author, TimeSpan? Duration, string? ThumbnailUrl);

/// <summary>One audio-only stream. <paramref name="Container"/> is e.g. "mp4" or "webm"; <paramref name="Size"/> in bytes when known.</summary>
public sealed record YouTubeAudioStream(string Url, string Container, long BitsPerSecond, long? Size);
