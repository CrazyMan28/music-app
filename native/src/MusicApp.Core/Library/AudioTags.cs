namespace MusicApp.Core.Library;

/// <summary>What an audio file's own tags say about it.</summary>
public sealed record AudioTags(string? Title, string? Artist, long DurationMs);

public interface IAudioTagReader
{
    /// <summary>The file's tags, or null when it has none that can be read. Never throws.</summary>
    AudioTags? Read(string file);
}

/// <summary>Reads tags with TagLibSharp.</summary>
public sealed class TagLibAudioTagReader : IAudioTagReader
{
    public AudioTags? Read(string file)
    {
        try
        {
            using var f = TagLib.File.Create(file);
            var title = Blank(f.Tag.Title);
            var artist = Blank(f.Tag.FirstPerformer) ?? Blank(f.Tag.FirstAlbumArtist);
            var duration = (long)Math.Round(f.Properties?.Duration.TotalMilliseconds ?? 0);
            return title == null && artist == null && duration <= 0 ? null : new AudioTags(title, artist, Math.Max(0, duration));
        }
#pragma warning disable CA1031 // A file TagLib cannot parse just has no tags.
        catch (Exception)
#pragma warning restore CA1031
        {
            return null;
        }
    }

    private static string? Blank(string? s) => string.IsNullOrWhiteSpace(s) ? null : s.Trim();
}
