namespace MusicApp.Core.Presence;

/// <summary>
/// "Listening to ..." on the user's Discord profile through the Discord desktop app's local IPC
/// (named pipe <c>\\.\pipe\discord-ipc-N</c> on Windows, <c>$XDG_RUNTIME_DIR/discord-ipc-N</c> on Linux;
/// protocol as in shared/src/desktopMain/.../presence/DiscordIpcTransport.kt). No sign-in, no secret.
/// Never throws into the caller: Discord missing or closed is a <see cref="DiscordStatus"/>.
/// </summary>
public interface IDiscordPresence : IAsyncDisposable
{
    event EventHandler<DiscordStatus>? StatusChanged;
    DiscordStatus Status { get; }

    Task ConnectAsync(CancellationToken ct = default);
    Task SetActivityAsync(ListeningActivity activity, CancellationToken ct = default);
    Task ClearActivityAsync(CancellationToken ct = default);
    Task DisconnectAsync();
}

public enum DiscordState { Off, Connecting, Connected, DiscordNotRunning, Problem }

public sealed record DiscordStatus(DiscordState State, string? UserName = null, string? Message = null);

public sealed record ListeningActivity(string Title, string Artist, string? ArtworkUrl, DateTimeOffset StartedAt, DateTimeOffset? EndsAt);
