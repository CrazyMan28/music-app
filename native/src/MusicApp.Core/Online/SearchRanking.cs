namespace MusicApp.Core.Online;

public static class JunkFilter
{
    public static bool IsLikelyCompilation(string title, TimeSpan? duration) => throw new NotImplementedException();
}

public static class CandidateRanker
{
    public static IReadOnlyList<YouTubeVideo> Rank(IReadOnlyList<YouTubeVideo> candidates, string title, string artist) => throw new NotImplementedException();
}
