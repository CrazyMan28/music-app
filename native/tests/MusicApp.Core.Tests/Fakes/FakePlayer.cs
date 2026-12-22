using MusicApp.Core.Library;
using MusicApp.Core.Playback;

namespace MusicApp.Core.Tests.Fakes;

/// <summary>A player whose state the test sets; raises Changed on every set.</summary>
public sealed class FakePlayer : IPlaybackController
{
    private NowPlaying? _current;

    public event EventHandler? Changed;
    public event EventHandler<string>? Error;

    public NowPlaying? Current
    {
        get => _current;
        set
        {
            _current = value;
            Changed?.Invoke(this, EventArgs.Empty);
        }
    }

    public bool HasListeners => Changed is not null;
    public string? LastError => null;
    public IReadOnlyList<Song> Queue => _current is null ? [] : [_current.Song];
    public int QueueIndex => _current is null ? -1 : 0;
    public bool Shuffle { get; set; }
    public RepeatMode Repeat { get; set; }
    public double Volume { get; set; }
    public void PlayQueue(IReadOnlyList<Song> songs, int startIndex) { }
    public void PlayAt(int queueIndex) { }
    public void PlayNext(Song song) { }
    public void AddToQueue(Song song) { }
    public void TogglePlayPause() { }
    public void Play() { }
    public void Pause() { }
    public void Previous() { }
    public void Next() { }
    public void Seek(TimeSpan position) { }
    public void Stop() => Current = null;
    public void Dispose() => Error?.Invoke(this, "unused");
}
