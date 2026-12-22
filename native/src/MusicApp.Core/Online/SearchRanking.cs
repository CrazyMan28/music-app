using System.Text.RegularExpressions;

namespace MusicApp.Core.Online;

/// <summary>
/// Spots uploads that are many songs in one (compilations, playlists, hour-long loops).
/// Ported from shared/src/commonMain/.../data/ranking/JunkFilter.kt.
/// </summary>
public static partial class JunkFilter
{
    /// <summary>No legitimate single-song upload runs this long.</summary>
    private static readonly TimeSpan MaxDuration = TimeSpan.FromMinutes(20);

    /// <summary>"Mix" uploads longer than this are DJ sets, not a single track.</summary>
    private static readonly TimeSpan MaxSingleMix = TimeSpan.FromMinutes(8);

    // "20 PHONK/FUNK SONGS", "TOP 50 HITS", "10 best tracks"
    [GeneratedRegex(@"\b\d{1,3}\+?\b[^|()\[\]]{0,40}?\b(songs|tracks|hits|phonks)\b", RegexOptions.IgnoreCase)]
    private static partial Regex NumberedCollection();

    // "phonk songs 2025", "best hits of 2024"
    [GeneratedRegex(@"\b(songs|tracks|hits)\b\s*(of\s+)?(19|20)\d\d\b", RegexOptions.IgnoreCase)]
    private static partial Regex YearCollection();

    [GeneratedRegex(@"\b(playlist|compilation|megamix|mega mix|nonstop|non-stop|full album|best of|mixtape|mashup mix|dj set)\b", RegexOptions.IgnoreCase)]
    private static partial Regex CollectionWords();

    // "1 hour", "2 hours of", "30 minutes"
    [GeneratedRegex(@"\b\d+\s*(hours?|hrs?|minutes|mins)\b", RegexOptions.IgnoreCase)]
    private static partial Regex LongForm();

    // "phonk mix", not "remix"
    [GeneratedRegex(@"(?<![a-z])mix\b", RegexOptions.IgnoreCase)]
    private static partial Regex StandaloneMix();

    public static bool IsLikelyCompilation(string title, TimeSpan? duration)
    {
        if (duration > MaxDuration) return true;
        if (NumberedCollection().IsMatch(title)) return true;
        if (YearCollection().IsMatch(title)) return true;
        if (CollectionWords().IsMatch(title)) return true;
        if (LongForm().IsMatch(title)) return true;
        return StandaloneMix().IsMatch(title) && (duration is null || duration > MaxSingleMix);
    }
}

/// <summary>
/// Orders search results so the real track comes first. Ported from
/// shared/src/commonMain/.../data/ranking/CandidateRanker.kt.
/// </summary>
public static partial class CandidateRanker
{
    private static readonly string[] GoodPhrases = ["official audio", "official video", "official music video"];
    private static readonly string[] BadWords =
    [
        "reaction", "tutorial", "how to", "interview", "podcast", "lyrics video",
        "lyric video", "1 hour", "10 hours", "full album", "playlist", "type beat",
        "compilation", "megamix", "nonstop", "songs 20",
    ];

    private const double CompilationPenalty = -3.0;
    private const double CoverPenalty = -0.5;
    private const double BadWordPenalty = -2.0;
    private const double GoodPhraseBonus = 0.5;
    private const double ChannelMatchBonus = 1.5;
    private const double TokenMatchBonus = 1.0;

    [GeneratedRegex("[^a-z0-9]+")]
    private static partial Regex NonAlphanumeric();

    /// <summary>Highest score first; the original order when nothing scores above zero.</summary>
    public static IReadOnlyList<YouTubeVideo> Rank(IReadOnlyList<YouTubeVideo> candidates, string title, string artist)
    {
        if (candidates.Count == 0) return candidates;
        var tokens = Tokenize($"{title} {artist}");
        var artistTokens = Tokenize(artist);
        var scored = candidates.Select(c => (Video: c, Score: Score(c, tokens, artistTokens))).ToList();
        var sorted = scored.OrderByDescending(s => s.Score).ToList();
        return (sorted[0].Score <= 0.0 ? scored : sorted).Select(s => s.Video).ToList();
    }

    private static double Score(YouTubeVideo candidate, HashSet<string> queryTokens, HashSet<string> artistTokens)
    {
        var titleLower = candidate.Title.ToLowerInvariant();
        var channelLower = candidate.Author.ToLowerInvariant();
        var titleTokens = Tokenize(candidate.Title);

        var score = queryTokens.Count(titleTokens.Contains) * TokenMatchBonus;
        if (GoodPhrases.Any(titleLower.Contains)) score += GoodPhraseBonus;
        if (artistTokens.Count > 0 && artistTokens.Any(channelLower.Contains)) score += ChannelMatchBonus;
        if (titleLower.Contains("cover")) score += CoverPenalty;
        score += BadWords.Count(titleLower.Contains) * BadWordPenalty;
        // Compilations are never "the song" the user wanted, even when every word matches.
        if (JunkFilter.IsLikelyCompilation(candidate.Title, candidate.Duration)) score += CompilationPenalty;
        return score;
    }

    private static HashSet<string> Tokenize(string text) =>
        NonAlphanumeric().Split(text.ToLowerInvariant()).Where(t => t.Length > 2).ToHashSet();
}
