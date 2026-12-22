using MusicApp.Core.Online;

namespace MusicApp.Core.Tests.Fakes;

public sealed class FakeAudioStreamResolver : IAudioStreamResolver
{
    public Dictionary<string, ResolvedAudioStream> Streams { get; } = new();
    public List<(string VideoId, string? Title, string? Artist)> Calls { get; } = [];

    public Task<ResolvedAudioStream> ResolveAsync(string videoId, string? fallbackTitle = null, string? fallbackArtist = null, CancellationToken ct = default)
    {
        lock (Calls) Calls.Add((videoId, fallbackTitle, fallbackArtist));
        return Streams.TryGetValue(videoId, out var s)
            ? Task.FromResult(s)
            : Task.FromException<ResolvedAudioStream>(new AudioStreamUnavailableException("No audio stream available for this video."));
    }
}
