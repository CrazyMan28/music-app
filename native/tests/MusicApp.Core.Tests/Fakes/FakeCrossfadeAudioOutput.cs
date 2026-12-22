using MusicApp.Core.Playback;

namespace MusicApp.Core.Tests.Fakes;

/// <summary>A preloading output that can also overlap songs; records the crossfade it was given.</summary>
public sealed class FakeCrossfadeAudioOutput : ICrossfadeAudioOutput
{
    private readonly FakePreloadingAudioOutput _inner = new();
    public List<TimeSpan> CrossfadeSets { get; } = [];

    public TimeSpan Crossfade { get => CrossfadeSets.Count == 0 ? TimeSpan.Zero : CrossfadeSets[^1]; set => CrossfadeSets.Add(value); }

    public event EventHandler<AudioSourceEventArgs>? Ended { add => _inner.Ended += value; remove => _inner.Ended -= value; }
    public event EventHandler<AudioFailedEventArgs>? Failed { add => _inner.Failed += value; remove => _inner.Failed -= value; }

    public void Preload(string? filePath) => _inner.Preload(filePath);
    public long Open(string filePath) => _inner.Open(filePath);
    public void Play() => _inner.Play();
    public void Pause() => _inner.Pause();
    public void Seek(TimeSpan position) => _inner.Seek(position);
    public TimeSpan Position => _inner.Position;
    public TimeSpan Duration => _inner.Duration;
    public double Volume { get => _inner.Volume; set => _inner.Volume = value; }
    public void Dispose() => _inner.Dispose();
}
