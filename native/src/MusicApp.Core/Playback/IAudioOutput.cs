namespace MusicApp.Core.Playback;

/// <summary>
/// The platform audio engine: Windows.Media.Playback.MediaPlayer on Windows, GStreamer playbin on Linux.
/// Plays one file at a time; <see cref="PlaybackController"/> owns the queue. Events may arrive on any thread.
/// </summary>
public interface IAudioOutput : IDisposable
{
    event EventHandler? Ended;
    event EventHandler<string>? Failed;

    void Open(string filePath);
    void Play();
    void Pause();
    void Seek(TimeSpan position);
    TimeSpan Position { get; }
    TimeSpan Duration { get; }
    /// <summary>0..1.</summary>
    double Volume { get; set; }
}
