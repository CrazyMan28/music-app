using MusicApp.Core.Playback;
using MusicApp.Core.Settings;

namespace MusicApp.Core.Presence;

public sealed class PresenceController : IAsyncDisposable
{
    public static readonly TimeSpan DefaultMinInterval = TimeSpan.FromSeconds(1);

    public PresenceController(IPlaybackController player, ISettingsStore settings, IDiscordPresence discord, TimeProvider? time = null, TimeSpan? minInterval = null) =>
        _ = (player, settings, discord, time, minInterval);

    public void Start() => throw new NotImplementedException();
    public Task WhenIdleAsync() => throw new NotImplementedException();
    public ValueTask DisposeAsync() => ValueTask.CompletedTask;
}
