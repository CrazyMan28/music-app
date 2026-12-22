namespace MusicApp.Core.Playback;

/// <summary>
/// The platform audio engine: Windows.Media.Playback.MediaPlayer on Windows, GStreamer playbin on Linux.
/// Plays one file at a time; <see cref="PlaybackController"/> owns the queue. Events may arrive on any thread.
/// </summary>
/// <remarks>
/// Every <see cref="Open"/> starts a new source and returns its number; <see cref="Ended"/> and
/// <see cref="Failed"/> carry the number of the source they are about. An event can be delivered after the
/// next <see cref="Open"/> (it was on its way from the engine's thread), so the controller ignores events
/// for any source but the one it opened last.
/// </remarks>
public interface IAudioOutput : IDisposable
{
    event EventHandler<AudioSourceEventArgs>? Ended;
    event EventHandler<AudioFailedEventArgs>? Failed;

    /// <summary>Loads <paramref name="filePath"/>, paused. Returns the new source's number, unique per output.</summary>
    long Open(string filePath);
    void Play();
    void Pause();
    void Seek(TimeSpan position);
    TimeSpan Position { get; }
    TimeSpan Duration { get; }
    /// <summary>0..1.</summary>
    double Volume { get; set; }
}

/// <summary>An event about the source <see cref="IAudioOutput.Open"/> numbered <paramref name="source"/>.</summary>
public class AudioSourceEventArgs(long source) : EventArgs
{
    public long Source { get; } = source;
}

/// <summary>The source numbered <paramref name="source"/> can't be played; <paramref name="message"/> is for the user.</summary>
public sealed class AudioFailedEventArgs(long source, string message) : AudioSourceEventArgs(source)
{
    public string Message { get; } = message;
}

/// <summary>
/// An output that can get the next file ready while the current one plays, so the change of song has no gap.
/// <see cref="PlaybackController"/> calls <see cref="Preload"/> whenever the song after the current one
/// changes (null: nothing plays next, drop what was preloaded). The next <see cref="IAudioOutput.Open"/> of that
/// file should then start at once.
/// </summary>
public interface IPreloadingAudioOutput : IAudioOutput
{
    void Preload(string? filePath);
}
