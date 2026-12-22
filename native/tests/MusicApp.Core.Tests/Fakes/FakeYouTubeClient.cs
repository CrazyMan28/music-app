using System.Runtime.CompilerServices;
using MusicApp.Core.Online;

namespace MusicApp.Core.Tests.Fakes;

/// <summary>A YouTube with canned search pages and streams; records what was asked.</summary>
public sealed class FakeYouTubeClient : IYouTubeClient
{
    /// <summary>Search pages per query. A page that is null throws, like a network error.</summary>
    public Dictionary<string, List<List<YouTubeVideo>?>> Pages { get; } = new();
    /// <summary>Streams per video id; a missing id throws (YouTube won't serve it).</summary>
    public Dictionary<string, List<YouTubeAudioStream>> Streams { get; } = new();
    public List<string> Searches { get; } = new();
    public List<string> StreamRequests { get; } = new();
    public int PagesFetched { get; private set; }

    public async IAsyncEnumerable<IReadOnlyList<YouTubeVideo>> SearchVideoPagesAsync(string query, [EnumeratorCancellation] CancellationToken ct = default)
    {
        Searches.Add(query);
        await Task.Yield();
        if (!Pages.TryGetValue(query, out var pages)) yield break;
        foreach (var page in pages)
        {
            ct.ThrowIfCancellationRequested();
            PagesFetched++;
            if (page is null) throw new HttpRequestException("network down");
            yield return page;
        }
    }

    public Task<IReadOnlyList<YouTubeAudioStream>> GetAudioStreamsAsync(string videoId, CancellationToken ct = default)
    {
        StreamRequests.Add(videoId);
        return Streams.TryGetValue(videoId, out var s)
            ? Task.FromResult<IReadOnlyList<YouTubeAudioStream>>(s)
            : Task.FromException<IReadOnlyList<YouTubeAudioStream>>(new InvalidOperationException("This video is not available"));
    }

    public static YouTubeVideo Video(string id, string title, string author = "Some Channel", int? seconds = 200, string? thumb = null) =>
        new(id, title, author, seconds is null ? null : TimeSpan.FromSeconds(seconds.Value), thumb);
}
