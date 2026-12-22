namespace MusicApp.Core.Online;

/// <summary>
/// The Search screen's YouTube search (no API key). Follows the old app's
/// <c>SongSearchRepositoryImpl.searchPage</c>: compilations are dropped, each page is ranked, and more
/// pages are fetched (at most <see cref="MaxPages"/>) until there are <see cref="EnoughSongs"/> songs.
/// </summary>
public sealed class YouTubeMusicSearch(IYouTubeClient youTube) : IMusicSearch
{
    public const int EnoughSongs = 8;
    public const int MaxPages = 3;

    public async Task<IReadOnlyList<SearchResult>> SearchAsync(string query, CancellationToken ct = default)
    {
        query = query.Trim();
        if (query.Length == 0) return [];

        var collected = new List<YouTubeVideo>();
        var seen = new HashSet<string>();
        var pages = 0;
        var pager = youTube.SearchVideoPagesAsync(query, ct).GetAsyncEnumerator(ct);
        await using var _ = pager.ConfigureAwait(false);
        while (pages < MaxPages && collected.Count < EnoughSongs)
        {
            IReadOnlyList<YouTubeVideo> page;
            try
            {
                if (!await pager.MoveNextAsync().ConfigureAwait(false)) break;
                page = pager.Current;
            }
            catch (Exception) when (collected.Count > 0 && !ct.IsCancellationRequested)
            {
                break; // keep what the earlier pages found
            }
            pages++;
            var songs = page.Where(v => !JunkFilter.IsLikelyCompilation(v.Title, v.Duration)).ToList();
            collected.AddRange(CandidateRanker.Rank(songs, query, "").Where(v => seen.Add(v.Id)));
        }
        return collected.Select(ToResult).ToList();
    }

    private static SearchResult ToResult(YouTubeVideo v) => new(v.Id, v.Title, SongTitles.CleanArtist(v.Author), v.Duration, v.ThumbnailUrl);
}
