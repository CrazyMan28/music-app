using MusicApp.Core.Online;

namespace MusicApp.Core.Tests.Fakes;

/// <summary>Canned YouTube results per query (empty for anything else); records the queries.</summary>
public sealed class FakeMusicSearch : IMusicSearch
{
    private readonly Lock _gate = new();
    public Dictionary<string, List<SearchResult>> Results { get; } = new();
    public List<string> Queries { get; } = [];
    /// <summary>When set, every search throws it.</summary>
    public Exception? Fail { get; set; }

    public Task<IReadOnlyList<SearchResult>> SearchAsync(string query, CancellationToken ct = default)
    {
        lock (_gate) Queries.Add(query);
        if (Fail is { } e) return Task.FromException<IReadOnlyList<SearchResult>>(e);
        return Task.FromResult<IReadOnlyList<SearchResult>>(Results.GetValueOrDefault(query)?.ToList() ?? []);
    }

    public static SearchResult Result(string videoId, string title, string artist = "Channel") =>
        new(videoId, title, artist, TimeSpan.FromSeconds(200), $"https://i.ytimg.com/vi/{videoId}/hq.jpg");
}
