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
    public AudioTags? Read(string file) => throw new NotImplementedException();
}
