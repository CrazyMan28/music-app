using MusicApp.Core.Playback;

namespace MusicApp.Core.Tests.Fakes;

/// <summary>SMTC / MPRIS stand-in: records every update and lets tests press buttons.</summary>
public sealed class FakeMediaControls : ISystemMediaControls
{
    private readonly Lock _gate = new();
    private readonly List<NowPlaying?> _updates = [];

    public event EventHandler<MediaButton>? ButtonPressed;

    public IReadOnlyList<NowPlaying?> Updates { get { lock (_gate) return _updates.ToList(); } }
    public NowPlaying? Last { get { lock (_gate) return _updates.Count == 0 ? null : _updates[^1]; } }
    public bool HasListeners => ButtonPressed is not null;

    public void Update(NowPlaying? nowPlaying) { lock (_gate) _updates.Add(nowPlaying); }
    public void Press(MediaButton button) => ButtonPressed?.Invoke(this, button);
    public bool Disposed { get; private set; }
    public void Dispose() => Disposed = true;
}
