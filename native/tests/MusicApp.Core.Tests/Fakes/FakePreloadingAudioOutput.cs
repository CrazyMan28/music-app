using MusicApp.Core.Playback;

namespace MusicApp.Core.Tests.Fakes;

/// <summary>An output that can preload the next file (gapless), recording every preload request.</summary>
public sealed class FakePreloadingAudioOutput : IPreloadingAudioOutput
{
    private readonly FakeAudioOutput _inner = new();
    private readonly List<string?> _preloaded = [];

    public IReadOnlyList<string?> Preloaded { get { lock (_preloaded) return _preloaded.ToList(); } }
    public FakeAudioOutput Inner => _inner;

    public event EventHandler<AudioSourceEventArgs>? Ended { add => _inner.Ended += value; remove => _inner.Ended -= value; }
    public event EventHandler<AudioFailedEventArgs>? Failed { add => _inner.Failed += value; remove => _inner.Failed -= value; }

    public void Preload(string? filePath) { lock (_preloaded) _preloaded.Add(filePath); }
    public long Open(string filePath) => _inner.Open(filePath);
    public void Play() => _inner.Play();
    public void Pause() => _inner.Pause();
    public void Seek(TimeSpan position) => _inner.Seek(position);
    public TimeSpan Position => _inner.Position;
    public TimeSpan Duration => _inner.Duration;
    public double Volume { get => _inner.Volume; set => _inner.Volume = value; }
    public void Dispose() => _inner.Dispose();
}
