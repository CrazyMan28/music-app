namespace MusicApp.Core.Ai;

public sealed record SongAlternate(string Title, string Artist);

/// <summary>What "Name that song" understood: the best guess, up to 3 alternates, and what to search for (SongQuery.kt).</summary>
public sealed record SongQuery(string Title, string Artist, IReadOnlyList<SongAlternate> Alternates, string SearchQuery)
{
    /// <summary>Broadened queries to try if the primary search comes back empty.</summary>
    public IReadOnlyList<string> FallbackQueries() => throw new NotImplementedException();

    /// <summary>A query typed by the user ("Just search directly instead"): no AI involved.</summary>
    public static SongQuery Manual(string title, string artist) => throw new NotImplementedException();
}

/// <summary>One AI-suggested song with the model's short reason why it fits.</summary>
public sealed record SongRecommendation(string Title, string Artist, string Reason)
{
    public string Key => throw new NotImplementedException();
    public SongQuery ToSongQuery() => throw new NotImplementedException();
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
