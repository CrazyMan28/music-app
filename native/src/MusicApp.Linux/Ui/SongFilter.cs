using MusicApp.Core.Library;

namespace MusicApp.Linux.Ui;

/// <summary>The Library filter: every word of the query must appear in the title or the artist.</summary>
public static class SongFilter
{
    public static bool Matches(Song song, string? query)
    {
        if (string.IsNullOrWhiteSpace(query)) return true;
        foreach (var word in query.Split(' ', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries))
        {
            if (!song.Title.Contains(word, StringComparison.OrdinalIgnoreCase) &&
                !song.Artist.Contains(word, StringComparison.OrdinalIgnoreCase))
                return false;
        }
        return true;
    }
}
