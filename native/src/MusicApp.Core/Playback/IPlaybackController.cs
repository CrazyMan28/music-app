using MusicApp.Core.Library;

namespace MusicApp.Core.Playback;

/// <summary>
/// The player: a queue of songs over an <see cref="IAudioOutput"/>, driven by the UI and by
/// <see cref="ISystemMediaControls"/> buttons. Thread-safe; <see cref="Changed"/> may fire on any thread.
/// </summary>
public interface IPlaybackController : IDisposable
{
    event EventHandler? Changed;

    NowPlaying? Current { get; }
    IReadOnlyList<Song> Queue { get; }
    int QueueIndex { get; }
    bool Shuffle { get; set; }
    RepeatMode Repeat { get; set; }
    /// <summary>0..1, saved in settings.</summary>
    double Volume { get; set; }

    /// <summary>Replaces the queue with <paramref name="songs"/> and plays the one at <paramref name="startIndex"/>.</summary>
    void PlayQueue(IReadOnlyList<Song> songs, int startIndex);
    void PlayNext(Song song);
    void AddToQueue(Song song);
    void TogglePlayPause();
    void Play();
    void Pause();
    /// <summary>Restarts the song when more than 3 s in, otherwise goes to the previous one.</summary>
    void Previous();
    void Next();
    void Seek(TimeSpan position);
    void Stop();
}
