using System.Text.RegularExpressions;

namespace MusicApp.Core.Online;

/// <summary>
/// Title and artist cleanup for what comes straight from YouTube. Ported from the old app's
/// <c>SongTitles</c> (shared/src/commonMain/.../ui/common/SongTitles.kt) and
/// <c>SearchViewModel.cleanArtist</c>.
/// </summary>
public static partial class SongTitles
{
    // Bracketed groups that only describe the upload, not the song.
    [GeneratedRegex(@"\s*[(\[]\s*[^()\[\]]*\b(official|video|audio|visuali[sz]er|lyrics?|mv|hd|hq|4k|explicit|color coded)\b[^()\[\]]*[)\]]", RegexOptions.IgnoreCase)]
    private static partial Regex NoiseGroup();

    // Unbracketed trailing noise: "... Official Music Video", "... | Lyrics", "... - Audio".
    [GeneratedRegex(@"\s*(?:[|/]\s*[^|/]*$|[-–]\s*(official\s+)?(music\s+)?(video|audio|lyrics?|visuali[sz]er)\s*$|\s+official\s+(music\s+)?(video|audio)\s*$)", RegexOptions.IgnoreCase)]
    private static partial Regex TrailingNoise();

    [GeneratedRegex(@"\s+[-–—]\s+")]
    private static partial Regex DashSeparator();

    [GeneratedRegex(@"\s{2,}")]
    private static partial Regex Spaces();

    [GeneratedRegex(@"[^\p{L}\p{N} ]")]
    private static partial Regex NotLetterDigitOrSpace();

    [GeneratedRegex("VEVO$", RegexOptions.IgnoreCase)]
    private static partial Regex VevoSuffix();

    [GeneratedRegex(@"\s*Official( Channel)?$", RegexOptions.IgnoreCase)]
    private static partial Regex OfficialSuffix();

    /// <summary>
    /// Display-only: "The Weeknd - Blinding Lights (Official Audio)" becomes "Blinding Lights". Keeps
    /// meaningful qualifiers such as "(feat. X)", "(Slowed + Reverb)", "(Live)" or "(Remix)". Never blank.
    /// </summary>
    public static string Clean(string title, string artist = "")
    {
        var t = title.Trim();
        if (t.Length == 0) return title;

        t = NoiseGroup().Replace(t, "");
        t = TrailingNoise().Replace(t, "");

        // "Artist - Title" -> "Title" when the prefix is (one of) the song's artist(s).
        var parts = DashSeparator().Split(t, 2);
        if (parts.Length == 2 && !string.IsNullOrWhiteSpace(parts[1]) && PrefixMatchesArtist(parts[0], artist)) t = parts[1];

        t = Spaces().Replace(t, " ").Trim().Trim('-', '–', '|', ' ');
        return string.IsNullOrWhiteSpace(t) ? title.Trim() : t;
    }

    /// <summary>"Artist - Topic", "ArtistVEVO" and "Artist Official" channels become "Artist".</summary>
    public static string CleanArtist(string channel)
    {
        var a = channel.EndsWith(" - Topic", StringComparison.Ordinal) ? channel[..^" - Topic".Length] : channel;
        a = VevoSuffix().Replace(a, "");
        a = OfficialSuffix().Replace(a, "");
        return a.Trim();
    }

    private static bool PrefixMatchesArtist(string prefix, string artist)
    {
        if (string.IsNullOrWhiteSpace(artist)) return false;
        var p = Normalize(prefix);
        var names = artist.Split(',', '&', '/').Select(Normalize).Where(n => !string.IsNullOrWhiteSpace(n)).Append(Normalize(artist));
        return names.Any(n => n == p || p.StartsWith(n + " ", StringComparison.Ordinal) || n.StartsWith(p + " ", StringComparison.Ordinal));
    }

    private static string Normalize(string s)
    {
        var lower = s.ToLowerInvariant();
        if (lower.EndsWith(" - topic", StringComparison.Ordinal)) lower = lower[..^" - topic".Length];
        return NotLetterDigitOrSpace().Replace(lower.Replace("vevo", ""), "").Trim();
    }
}
