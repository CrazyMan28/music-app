using MusicApp.Core.Library;
using MusicApp.Core.Settings;

namespace MusicApp.Core.Playback;

public sealed class PlaybackController : IPlaybackController
{
    public PlaybackController(IAudioOutput audio, ISystemMediaControls mediaControls, ISettingsStore settings, Random? random = null) =>
        _ = (audio, mediaControls, settings, random);

    public event EventHandler? Changed;
    public event EventHandler<string>? Error;
    public string? LastError => throw new NotImplementedException(Changed?.ToString() + Error);
    public NowPlaying? Current => throw new NotImplementedException();
    public IReadOnlyList<Song> Queue => throw new NotImplementedException();
    public int QueueIndex => throw new NotImplementedException();
    public bool Shuffle { get => throw new NotImplementedException(); set => throw new NotImplementedException(); }
    public RepeatMode Repeat { get => throw new NotImplementedException(); set => throw new NotImplementedException(); }
    public double Volume { get => throw new NotImplementedException(); set => throw new NotImplementedException(); }
    public void PlayQueue(IReadOnlyList<Song> songs, int startIndex) => throw new NotImplementedException();
    public void PlayAt(int queueIndex) => throw new NotImplementedException();
    public void PlayNext(Song song) => throw new NotImplementedException();
    public void AddToQueue(Song song) => throw new NotImplementedException();
    public void TogglePlayPause() => throw new NotImplementedException();
    public void Play() => throw new NotImplementedException();
    public void Pause() => throw new NotImplementedException();
    public void Previous() => throw new NotImplementedException();
    public void Next() => throw new NotImplementedException();
    public void Seek(TimeSpan position) => throw new NotImplementedException();
    public void Stop() => throw new NotImplementedException();
    public void Dispose() => throw new NotImplementedException();
}
