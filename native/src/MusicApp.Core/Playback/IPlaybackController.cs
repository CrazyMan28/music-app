using MusicApp.Core.Library;

namespace MusicApp.Core.Playback;

/// <summary>
/// The player: a queue of songs over an <see cref="IAudioOutput"/>, driven by the UI and by
/// <see cref="ISystemMediaControls"/> buttons. Thread-safe; <see cref="Changed"/> may fire on any thread.
/// </summary>
public interface IPlaybackController : IDisposable
{
    event EventHandler? Changed;

    /// <summary>A song could not be played (it is skipped); the message is for the user.</summary>
    event EventHandler<string>? Error;

    /// <summary>The last playback problem, or null; cleared when the user starts something new.</summary>
    string? LastError { get; }

    NowPlaying? Current { get; }
    /// <summary>The queue in play order (shuffled order while <see cref="Shuffle"/> is on).</summary>
    IReadOnlyList<Song> Queue { get; }
    /// <summary>Position of the current song in <see cref="Queue"/>, or -1 when nothing is loaded.</summary>
    int QueueIndex { get; }
    bool Shuffle { get; set; }
    RepeatMode Repeat { get; set; }
    /// <summary>0..1, saved in settings.</summary>
    double Volume { get; set; }

    /// <summary>Replaces the queue with <paramref name="songs"/> and plays the one at <paramref name="startIndex"/>.</summary>
    void PlayQueue(IReadOnlyList<Song> songs, int startIndex);
    /// <summary>Plays the song at <paramref name="queueIndex"/> of <see cref="Queue"/>.</summary>
    void PlayAt(int queueIndex);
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

    /// <summary>
    /// Mutes, remembering the volume, or unmutes back to it (half volume when there is nothing to go back to).
    /// The one mute memory: the mute button, the mute key and the tray all use this.
    /// </summary>
    void ToggleMute() => Volume = Volume > 0 ? 0 : 0.5;

    /// <summary>The song that plays when this one ends (per <see cref="Repeat"/>), or null; for preloading and "Up next".</summary>
    Song? Upcoming => null;
}
