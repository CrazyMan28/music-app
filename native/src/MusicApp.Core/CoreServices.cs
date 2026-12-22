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

    /// <summary>Stop after N minutes or at the end of the song, with a fade-out.</summary>
    public SleepTimer SleepTimer { get; init; } = null!;
    /// <summary>Keyboard shortcuts: the apps turn key events into <see cref="KeyChord"/>s and call <see cref="PlayerShortcuts.Handle"/>.</summary>
    public PlayerShortcuts Shortcuts { get; init; } = null!;
    /// <summary>Pauses when headphones are unplugged; null when the app passed no <see cref="CoreServicesOptions.AudioDevices"/>.</summary>
    public HeadphoneAutoPause? HeadphoneGuard { get; init; }

    /// <summary>What happened to the library at startup (backup made, songs recovered), for a one-time notice.</summary>
    public required LibraryStartupReport StartupReport { get; init; }

    /// <summary>Discord App ID used for "Listening to" (the same app as the phone).</summary>
    public const string DiscordApplicationId = "1584451436337696870";

    private IAudioOutput? _audio;
    private ISystemMediaControls? _mediaControls;
    private PresenceController? _presence;
    private DownloadService? _downloads;
    private IDisposable? _library;
    private PlaybackResume? _resume;
    private IAudioDeviceMonitor? _devices;
    private int _disposed;

    /// <summary>Opens the library (backup first, recovery if needed) and wires every service.</summary>
    public static async Task<CoreServices> CreateAsync(
        AppPaths paths, IAudioOutput audio, ISystemMediaControls mediaControls,
        CoreServicesOptions? options = null, CancellationToken ct = default)
    {
        options ??= new CoreServicesOptions();
        paths.CreateDataDirectory();
        var settings = new JsonSettingsStore(paths.SettingsFile);
        var legacyLiked = options.LegacyLikedPlaylistId ?? (() => LegacyJavaPreferences.ReadLikedPlaylistId(
            OperatingSystem.IsWindows() ? OsKind.Windows : OsKind.Linux,
            Environment.GetFolderPath(Environment.SpecialFolder.UserProfile)));
        var (library, report) = await LibraryBootstrap.OpenAsync(
            paths, new LibraryBootstrapOptions { LikedPlaylist = new SettingsLikedPlaylist(settings, legacyLiked) }, ct).ConfigureAwait(false);

        var youTube = options.YouTube ?? new YoutubeExplodeClient();
        var downloads = new DownloadService(paths, new YouTubeAudioResolver(youTube), library);
        var player = new PlaybackController(audio, mediaControls, settings, loudness: options.Loudness ?? new ReplayGainTagReader());
        var resume = new PlaybackResume(player, new PlaybackSessionStore(paths.PlaybackSessionFile), settings);
        try
        {
            await resume.RestoreAsync(library, ct).ConfigureAwait(false);
        }
        catch (Exception e) when (e is IOException or InvalidOperationException or Microsoft.Data.Sqlite.SqliteException)
        {
            // Resuming is a convenience: start with an empty player rather than not at all.
        }
        resume.Start();
        var sleep = new SleepTimer(player);
        var headphones = options.AudioDevices is { } devices ? new HeadphoneAutoPause(player, devices, settings) : null;
        var discord = options.Discord ?? new DiscordIpcPresence(DiscordApplicationId);
        var presence = new PresenceController(player, settings, discord);
        presence.Start();

        return new CoreServices
        {
            Paths = paths,
            Library = library,
            Settings = settings,
            Secrets = options.Secrets ?? FileSecretStore.ForThisMachine(paths),
            Search = new YouTubeMusicSearch(youTube),
            Downloads = downloads,
            Player = player,
            Discord = discord,
            SleepTimer = sleep,
            Shortcuts = new PlayerShortcuts(player),
            HeadphoneGuard = headphones,
            StartupReport = report,
            _audio = audio,
            _mediaControls = mediaControls,
            _presence = presence,
            _downloads = downloads,
            _library = library,
            _resume = resume,
            _devices = options.AudioDevices,
        };
    }

    /// <summary>Completes when the Discord mirror has sent everything pending (tests and shutdown).</summary>
    public Task WhenPresenceIdleAsync() => _presence?.WhenIdleAsync() ?? Task.CompletedTask;

    /// <summary>Stops sharing, closes Discord, the player, downloads and the library. Safe to call twice.</summary>
    /// <remarks>
    /// Runs on the thread pool, never on the caller's context: an app may block its UI thread on this during
    /// shutdown, and a continuation posted to that thread would never run.
    /// </remarks>
    public ValueTask DisposeAsync()
    {
        if (Interlocked.Exchange(ref _disposed, 1) == 1) return ValueTask.CompletedTask;
        return new ValueTask(Task.Run(DisposeServicesAsync));
    }

    private async Task DisposeServicesAsync()
    {
        if (_presence is not null) await _presence.DisposeAsync().ConfigureAwait(false);
        await Discord.DisposeAsync().ConfigureAwait(false);
        SleepTimer?.Dispose();
        HeadphoneGuard?.Dispose();
        _devices?.Dispose();
        _resume?.Dispose(); // saves the final position: before the player goes
        Player.Dispose();
        _audio?.Dispose();
        _mediaControls?.Dispose();
        // Downloads first: a running one still writes to the library until it has stopped.
        if (_downloads is not null) await _downloads.DisposeAsync().ConfigureAwait(false);
        _library?.Dispose();
    }
}

/// <summary>Replaceable parts, for tests and for the apps' demo mode.</summary>
public sealed record CoreServicesOptions
{
    public IDiscordPresence? Discord { get; init; }
    public IYouTubeClient? YouTube { get; init; }
    public ISecretStore? Secrets { get; init; }
    /// <summary>The OS audio devices, for "pause when headphones are unplugged"; null when the app has none.</summary>
    public IAudioDeviceMonitor? AudioDevices { get; init; }
    /// <summary>Reads songs' loudness for "Normalize volume"; defaults to their ReplayGain tags.</summary>
    public ILoudnessAnalyzer? Loudness { get; init; }
    /// <summary>Reads the old app's "Liked Songs" playlist id; defaults to its Java preferences.</summary>
    public Func<long?>? LegacyLikedPlaylistId { get; init; }
}

/// <summary>Startup outcome. <see cref="RecoveredSongs"/> &gt; 0 when songs were rebuilt from the music folder.</summary>
public sealed record LibraryStartupReport(string? BackupFile, int SongCount, int RecoveredSongs, string? Problem);
