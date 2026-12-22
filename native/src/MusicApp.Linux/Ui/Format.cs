namespace MusicApp.Linux.Ui;

/// <summary>Text shown in the UI.</summary>
public static class Format
{
    /// <summary>"3:05", or "1:02:03" from an hour.</summary>
    public static string Duration(TimeSpan t)
    {
        if (t < TimeSpan.Zero) t = TimeSpan.Zero;
        var total = (long)t.TotalSeconds;
        var (h, m, s) = (total / 3600, total / 60 % 60, total % 60);
        return h > 0 ? $"{h}:{m:00}:{s:00}" : $"{m}:{s:00}";
    }

    public static string Duration(long ms) => Duration(TimeSpan.FromMilliseconds(ms));

    public static string SongCount(int n) => n == 1 ? "1 song" : $"{n} songs";
}
