using MusicApp.Core.Library;
using MusicApp.Core.Online;
using MusicApp.Core.Playback;
using MusicApp.Core.Platform;
using MusicApp.Core.Presence;
using MusicApp.Core.Settings;

namespace MusicApp.Core;

/// <summary>
/// Everything a native app needs, wired together. The Windows and Linux apps create this once at
/// startup with their platform audio output and media controls, and dispose it on exit.
/// </summary>
public sealed class CoreServices : IAsyncDisposable
{
    public required AppPaths Paths { get; init; }
    public required ILibraryStore Library { get; init; }
    public required ISettingsStore Settings { get; init; }
    public required ISecretStore Secrets { get; init; }
    public required IMusicSearch Search { get; init; }
    public required IDownloadService Downloads { get; init; }
    public required IPlaybackController Player { get; init; }
    public required IDiscordPresence Discord { get; init; }

    /// <summary>What happened to the library at startup (backup made, songs recovered), for a one-time notice.</summary>
    public required LibraryStartupReport StartupReport { get; init; }

    /// <summary>Discord App ID used for "Listening to" (the same app as the phone).</summary>
    public const string DiscordApplicationId = "1584451436337696870";

    /// <summary>Opens the library (backup first, recovery if needed) and wires every service.</summary>
    public static Task<CoreServices> CreateAsync(AppPaths paths, IAudioOutput audio, ISystemMediaControls mediaControls, CancellationToken ct = default) =>
        throw new NotImplementedException("Stage 1 integration.");

    public ValueTask DisposeAsync() => throw new NotImplementedException("Stage 1 integration.");
}

/// <summary>Startup outcome. <see cref="RecoveredSongs"/> &gt; 0 when songs were rebuilt from the music folder.</summary>
public sealed record LibraryStartupReport(string? BackupFile, int SongCount, int RecoveredSongs, string? Problem);
