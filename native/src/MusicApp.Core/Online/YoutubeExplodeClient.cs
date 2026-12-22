using System.Runtime.CompilerServices;
using YoutubeExplode;
using YoutubeExplode.Search;

namespace MusicApp.Core.Online;

/// <summary>The real <see cref="IYouTubeClient"/>, on the YoutubeExplode library (no API key).</summary>
public sealed class YoutubeExplodeClient : IYouTubeClient
{
    private readonly YoutubeClient _client;

    public YoutubeExplodeClient() => _client = new YoutubeClient();

    /// <summary>Uses <paramref name="http"/> for every request (the app's shared client, or a test handler).</summary>
    public YoutubeExplodeClient(HttpClient http) => _client = new YoutubeClient(http);

    public async IAsyncEnumerable<IReadOnlyList<YouTubeVideo>> SearchVideoPagesAsync(string query, [EnumeratorCancellation] CancellationToken ct = default)
    {
        await foreach (var batch in _client.Search.GetResultBatchesAsync(query, SearchFilter.Video, ct).ConfigureAwait(false))
        {
            yield return batch.Items.OfType<VideoSearchResult>()
                .Select(v => new YouTubeVideo(
                    v.Id.Value,
                    v.Title,
                    v.Author.ChannelTitle,
                    v.Duration,
                    v.Thumbnails.OrderByDescending(t => t.Resolution.Height).FirstOrDefault()?.Url))
                .ToList();
        }
    }

    public async Task<IReadOnlyList<YouTubeAudioStream>> GetAudioStreamsAsync(string videoId, CancellationToken ct = default)
    {
        var manifest = await _client.Videos.Streams.GetManifestAsync(videoId, ct).ConfigureAwait(false);
        return manifest.GetAudioOnlyStreams()
            .Select(s => new YouTubeAudioStream(s.Url, s.Container.Name, s.Bitrate.BitsPerSecond, s.Size.Bytes))
            .ToList();
    }
}
