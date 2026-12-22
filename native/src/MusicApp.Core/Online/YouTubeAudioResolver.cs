namespace MusicApp.Core.Online;

public sealed class YouTubeAudioResolver(IYouTubeClient youTube) : IAudioStreamResolver
{
    private readonly IYouTubeClient _youTube = youTube;
    public Task<ResolvedAudioStream> ResolveAsync(string videoId, string? fallbackTitle = null, string? fallbackArtist = null, CancellationToken ct = default) =>
        throw new NotImplementedException(_youTube.ToString());

    public static bool IsSameSong(string wantedTitle, string candidateTitle) => throw new NotImplementedException();
}
