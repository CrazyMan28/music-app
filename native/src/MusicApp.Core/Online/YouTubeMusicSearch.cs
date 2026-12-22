namespace MusicApp.Core.Online;

public sealed class YouTubeMusicSearch(IYouTubeClient youTube) : IMusicSearch
{
    private readonly IYouTubeClient _youTube = youTube;
    public Task<IReadOnlyList<SearchResult>> SearchAsync(string query, CancellationToken ct = default) => throw new NotImplementedException(_youTube.ToString());
}
