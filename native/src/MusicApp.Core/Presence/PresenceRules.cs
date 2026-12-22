using MusicApp.Core.Playback;

namespace MusicApp.Core.Presence;

public static class PresenceMapper
{
    public static ListeningActivity? Map(NowPlaying? state, DateTimeOffset now) => throw new NotImplementedException();
}

public abstract record PresenceAction
{
    public sealed record Show(ListeningActivity Activity) : PresenceAction;
    public sealed record Clear : PresenceAction;
    public sealed record Nothing : PresenceAction;
}

public sealed class PresenceDecider(TimeSpan? seekTolerance = null)
{
    public ListeningActivity? Shown => throw new NotImplementedException(seekTolerance.ToString());
    public PresenceAction Next(ListeningActivity? desired) => throw new NotImplementedException();
    public void Applied(PresenceAction action) => throw new NotImplementedException();
    public void Forget() => throw new NotImplementedException();
}
