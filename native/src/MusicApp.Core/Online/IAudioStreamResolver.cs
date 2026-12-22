namespace MusicApp.Core.Online;

/// <summary>Finds the audio stream to download for a video.</summary>
public interface IAudioStreamResolver
{
    /// <summary>
    /// The best audio-only stream of <paramref name="videoId"/>. When YouTube will not serve that upload and
    /// <paramref name="fallbackTitle"/> is given, another upload of the same song is used instead.
    /// Throws <see cref="AudioStreamUnavailableException"/> when there is none.
    /// </summary>
    Task<ResolvedAudioStream> ResolveAsync(string videoId, string? fallbackTitle = null, string? fallbackArtist = null, CancellationToken ct = default);
}

/// <summary>A downloadable stream. <paramref name="FileExtension"/> is the old app's choice: m4a, webm, mp3, ogg or audio.</summary>
public sealed record ResolvedAudioStream(string Url, string FileExtension, long BitsPerSecond, long? Size);

public sealed class AudioStreamUnavailableException(string message, Exception? inner = null) : Exception(message, inner);
