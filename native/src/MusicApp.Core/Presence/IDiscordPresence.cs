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

/// <summary>What Discord shows: "Listening to <paramref name="Title"/>", <paramref name="Artist"/> underneath.</summary>
/// <param name="ArtworkUrl">A public https image, or null for the uploaded MusicApp logo.</param>
/// <param name="StartedAt">When the song (re)started, for the elapsed bar; ignored while <paramref name="Paused"/>.</param>
/// <param name="EndsAt">When it will end, or null when the length is unknown or while paused.</param>
/// <param name="Paused">Shows the song without a running clock.</param>
/// <param name="TrackKey">Identifies the track (the song id), so a change of song is never mistaken for a seek.</param>
public sealed record ListeningActivity(string Title, string Artist, string? ArtworkUrl, DateTimeOffset StartedAt, DateTimeOffset? EndsAt, bool Paused = false, long TrackKey = 0)
{
    /// <summary>Where others can listen (the song on YouTube Music), shown as a button; null for none.</summary>
    public string? ListenUrl { get; init; }
}

/// <summary>Rich Presence art assets uploaded in the Discord Developer Portal (docs/discord-setup.md).</summary>
public sealed record DiscordAssets
{
    public string Logo { get; init; } = "musicapp_logo";
    /// <summary>Small "playing" icon, or null to show the logo.</summary>
    public string? Playing { get; init; }
    /// <summary>Small "paused" icon, or null to show the logo.</summary>
    public string? Paused { get; init; }
}
