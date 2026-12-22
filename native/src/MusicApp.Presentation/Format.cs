using System.Globalization;

namespace MusicApp.Presentation;

/// <summary>How times, sizes and counts read on screen.</summary>
public static class Format
{
    /// <summary>"3:05", or "1:02:03" from one hour up. Negative times read as "0:00".</summary>
    public static string Duration(TimeSpan time)
    {
        if (time < TimeSpan.Zero) time = TimeSpan.Zero;
        var total = (long)time.TotalSeconds;
        var hours = total / 3600;
        var minutes = total % 3600 / 60;
        var seconds = total % 60;
        return hours > 0
            ? string.Create(CultureInfo.InvariantCulture, $"{hours}:{minutes:00}:{seconds:00}")
            : string.Create(CultureInfo.InvariantCulture, $"{minutes}:{seconds:00}");
    }

    public static string Duration(long milliseconds) => Duration(TimeSpan.FromMilliseconds(milliseconds));

    /// <summary>"1023 bytes", "1.5 KB", "5.0 MB", "3.29 GB" (1 KB = 1024 bytes, as Explorer counts).</summary>
    public static string Size(long bytes, IFormatProvider? culture = null)
    {
        culture ??= CultureInfo.CurrentCulture;
        if (bytes < 0) bytes = 0;
        const double kb = 1024, mb = kb * 1024, gb = mb * 1024;
        return bytes switch
        {
            1 => "1 byte",
            < 1024 => string.Format(culture, "{0} bytes", bytes),
            < 1024 * 1024 => string.Format(culture, "{0:0.0} KB", bytes / kb),
            < 1024L * 1024 * 1024 => string.Format(culture, "{0:0.0} MB", bytes / mb),
            _ => string.Format(culture, "{0:0.00} GB", bytes / gb),
        };
    }

    public static string SongCount(int count, IFormatProvider? culture = null) => count switch
    {
        0 => "No songs",
        1 => "1 song",
        _ => string.Format(culture ?? CultureInfo.CurrentCulture, "{0:N0} songs", count),
    };
}
