using MusicApp.Core.Playback;

namespace MusicApp.Presentation.Tests.Fakes;

/// <summary>An audio output that plays nothing, for tests that need a real <see cref="PlaybackController"/>.</summary>
internal sealed class SilentAudioOutput : IAudioOutput
{
    private long _source;
    public event EventHandler<AudioSourceEventArgs>? Ended;
    public event EventHandler<AudioFailedEventArgs>? Failed;
    public bool Playing { get; private set; }
    public long Open(string filePath) { Playing = false; Position = TimeSpan.Zero; return ++_source; }
    public void Play() => Playing = true;
    public void Pause() => Playing = false;
    public void Seek(TimeSpan position) => Position = position;
    public TimeSpan Position { get; set; }
    public TimeSpan Duration { get; set; } = TimeSpan.FromMinutes(3);
    public double Volume { get; set; } = 1;
    public void RaiseEnded() => Ended?.Invoke(this, new AudioSourceEventArgs(_source));
    public void RaiseFailed(string message) => Failed?.Invoke(this, new AudioFailedEventArgs(_source, message));
    public void Dispose() { }
}

internal sealed class NoMediaControls : ISystemMediaControls
{
    public event EventHandler<MediaButton>? ButtonPressed;
    public void Press(MediaButton button) => ButtonPressed?.Invoke(this, button);
    public void Update(NowPlaying? nowPlaying) { }
    public void Dispose() { }
}
