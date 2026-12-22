namespace MusicApp.Core.Ai;

public sealed record SongAlternate(string Title, string Artist);

/// <summary>What "Name that song" understood: the best guess, up to 3 alternates, and what to search for (SongQuery.kt).</summary>
public sealed record SongQuery(string Title, string Artist, IReadOnlyList<SongAlternate> Alternates, string SearchQuery)
{
    /// <summary>Broadened queries to try if the primary search comes back empty (alternates as "title artist").</summary>
    public IReadOnlyList<string> FallbackQueries() =>
        Alternates.Select(a => $"{a.Title} {a.Artist}".Trim()).Where(q => q.Length > 0).ToList();

    /// <summary>A query typed by the user ("Just search directly instead"): no AI involved.</summary>
    public static SongQuery Manual(string title, string artist) =>
        new(title.Trim(), artist.Trim(), [], JoinNonBlank(title, artist));

    internal static string JoinNonBlank(string title, string artist) =>
        string.Join(' ', new[] { title.Trim(), artist.Trim() }.Where(s => s.Length > 0));
}

/// <summary>One AI-suggested song with the model's short reason why it fits.</summary>
public sealed record SongRecommendation(string Title, string Artist, string Reason)
{
    /// <summary>Identity for lookups and de-duplication: lower-case "title|artist".</summary>
    public string Key => $"{Title.ToLowerInvariant()}|{Artist.ToLowerInvariant()}";

    public SongQuery ToSongQuery() => new(Title, Artist, [], SongQuery.JoinNonBlank(Title, Artist));
}

/// <summary>A Discover answer: a one-line framing of the vibe plus the suggested songs.</summary>
public sealed record AiRecommendations(string Summary, IReadOnlyList<SongRecommendation> Songs);

/// <summary>An AI answer, or what to tell the user instead (NetworkResult). Cancellation is thrown, never returned.</summary>
public sealed record AiResult<T>
{
    private AiResult(T? value, string? error) { Value = value; Error = error; }

    public T? Value { get; }

    /// <summary>Words for the user; null on success.</summary>
    public string? Error { get; }

    public bool IsSuccess => Error is null;

    public static AiResult<T> Success(T value) => new(value, null);
    public static AiResult<T> Failure(string message) => new(default, message);
}
