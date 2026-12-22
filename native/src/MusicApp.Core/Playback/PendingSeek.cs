namespace MusicApp.Core.Playback;

/// <summary>Placeholder: red phase.</summary>
public sealed class PendingSeek
{
    public bool Request(TimeSpan position, bool canSeek) => true;
    public TimeSpan Position(TimeSpan engine) => engine;
    public TimeSpan? TakeWhenSeekable(bool canSeek) => null;
    public void Reset() { }
}
