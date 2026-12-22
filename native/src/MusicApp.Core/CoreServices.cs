using MusicApp.Core.Ai;
using MusicApp.Core.Library;
using MusicApp.Core.Online;
using MusicApp.Core.Playback;
using MusicApp.Core.Platform;
using MusicApp.Core.Presence;
using MusicApp.Core.Settings;
using MusicApp.Core.Sync;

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

    /// <summary>"Name that song", Discover, readiness and the AI choice (cloud provider or on-device).</summary>
    public IAiAssistant Ai { get; init; } = null!;

    /// <summary>Mistral, OpenRouter or a local server, as selected in settings (also connection tests and local server detection).</summary>
    public ICloudAi CloudAi { get; init; } = null!;

    /// <summary>The library chat's saved sessions and messages (the shared chat tables).</summary>
    public IChatStore Chats { get; init; } = null!;

    /// <summary>Song labels (shared with the phone).</summary>
    public ILabelStore Labels { get; init; } = null!;

    /// <summary>Library chat: tools over the library, deletes only after <see cref="LibraryChatAssistant.ConfirmPendingAsync"/>.</summary>
    public LibraryChatAssistant ChatAssistant { get; init; } = null!;

    /// <summary>On-device models in <c>&lt;data&gt;/models</c>: catalog, downloads, import, delete, active pick.</summary>
    public LocalModelStore Models { get; init; } = null!;

    /// <summary>The on-device engine (llama.cpp). Rarely needed directly: <see cref="Ai"/> routes to it.</summary>
    public IOnDeviceAi OnDeviceAi { get; init; } = null!;

    /// <summary>Sync with the user's phone and other computers, and "Host sync on this computer".</summary>
    public ISyncService Sync { get; init; } = null!;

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
    private LocalModelStore? _models;
    private OnDeviceAiEngine? _engine;
    private AiAssistant? _assistant;
    private CloudAiClient? _cloudAi;
    private SqliteChatStore? _chats;
    private HttpClient? _modelHttp;
    private SyncService? _sync;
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

        var secrets = options.Secrets ?? FileSecretStore.ForThisMachine(paths);
        var search = new YouTubeMusicSearch(youTube);
        var ai = CreateAi(paths, settings, secrets, library, search, downloads, options);
        var sync = SyncService.Create(library, paths, settings, secrets, new SyncServiceOptions
        {
            DeviceName = options.SyncDeviceName,
            LegacyPreferences = options.LegacySyncPreferences,
            Time = options.SyncTime,
            Host = options.SyncHost,
            Engine = options.SyncEngine,
        });
        // Chats and labels are written through their own connection: their changes are worth a sync too.
        ai.Chats.Changed += (_, _) => sync.NotifyLocalChange();
        // ...and chats sync writes are news to the chat screen, which listens to the chat store.
        sync.ChatsArrived += (_, _) => ai.Chats.NotifyChangedElsewhere();

        return new CoreServices
        {
            Paths = paths,
            Library = library,
            Settings = settings,
            Secrets = secrets,
            Search = search,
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
            Ai = ai.Assistant,
            CloudAi = ai.Cloud,
            Chats = ai.Chats,
            Labels = ai.Chats,
            ChatAssistant = ai.ChatAssistant,
            Models = ai.Models,
            OnDeviceAi = ai.Engine,
            _models = ai.Models,
            _engine = ai.Engine,
            _assistant = ai.Assistant,
            _cloudAi = ai.Cloud,
            _chats = ai.Chats,
            _modelHttp = ai.ModelHttp,
            Sync = sync,
            _sync = sync,
        };
    }

    private sealed record AiParts(CloudAiClient Cloud, SqliteChatStore Chats, LibraryChatAssistant ChatAssistant,
        LocalModelStore Models, OnDeviceAiEngine Engine, AiAssistant Assistant, HttpClient ModelHttp);

    /// <summary>The AI: old app's setup imported once, cloud client, chat store on the library file, models folder, engine.</summary>
    private static AiParts CreateAi(AppPaths paths, ISettingsStore settings, ISecretStore secrets, SqliteLibraryStore library,
        IMusicSearch search, IDownloadService downloads, CoreServicesOptions options)
    {
        var readLegacy = options.LegacyAi ?? (() => LegacyAiImport.ReadOldApp(paths,
            OperatingSystem.IsWindows() ? OsKind.Windows : OsKind.Linux, Environment.GetFolderPath(Environment.SpecialFolder.UserProfile)));
        if (!settings.Current.LegacyAiImported) LegacyAiImport.Apply(readLegacy(), settings, secrets);

        var cloud = new CloudAiClient(settings, secrets, options.AiHttpHandler);
        var chats = SqliteChatStore.Open(paths.DatabaseFile, new ChatStoreOptions { ReadOnly = library.IsReadOnly });
        var chatAssistant = new LibraryChatAssistant(cloud, chats, new LibraryChatToolExecutor(library, chats, search, downloads), library);
        var engine = new OnDeviceAiEngine(options.LlamaBackend ?? new LlamaSharpBackend());
        // Model files are big: no overall timeout, the downloader reads in chunks and honours cancellation.
        var modelHttp = options.ModelDownloadHandler is { } handler
            ? new HttpClient(handler, disposeHandler: false) { Timeout = Timeout.InfiniteTimeSpan }
            : new HttpClient(new SocketsHttpHandler { ConnectTimeout = TimeSpan.FromSeconds(30) }) { Timeout = Timeout.InfiniteTimeSpan };
        var models = new LocalModelStore(LocalModelStore.ModelsDirectoryFor(paths), settings, new ModelFileDownloader(modelHttp),
            new LocalModelStoreOptions { ReleaseFile = async (path, ct) => await engine.ReleaseAsync(path, ct).ConfigureAwait(false) });
        var assistant = new AiAssistant(settings, secrets, cloud, engine, models, search);
        return new AiParts(cloud, chats, chatAssistant, models, engine, assistant, modelHttp);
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
        // The place in the song first: quick, and the app gives shutdown only a few seconds.
        _resume?.Dispose();
        // Then sync: a pass reads and writes the library and the music folder until it has stopped.
        if (_sync is not null) await _sync.DisposeAsync().ConfigureAwait(false);
        if (_presence is not null) await _presence.DisposeAsync().ConfigureAwait(false);
        await Discord.DisposeAsync().ConfigureAwait(false);
        SleepTimer?.Dispose();
        HeadphoneGuard?.Dispose();
        _devices?.Dispose();
        Player.Dispose();
        _audio?.Dispose();
        _mediaControls?.Dispose();
        // Downloads first: a running one still writes to the library until it has stopped.
        if (_downloads is not null) await _downloads.DisposeAsync().ConfigureAwait(false);
        // Model downloads keep their .part files to resume next time; the engine frees a loaded model.
        if (_models is not null) await _models.DisposeAsync().ConfigureAwait(false);
        _modelHttp?.Dispose();
        _assistant?.Dispose();
        _engine?.Dispose();
        _cloudAi?.Dispose();
        _chats?.Dispose();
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
    /// <summary>Handler for every AI request (cloud and local server); defaults to real sockets.</summary>
    public HttpMessageHandler? AiHttpHandler { get; init; }
    /// <summary>Handler for model downloads; defaults to real sockets.</summary>
    public HttpMessageHandler? ModelDownloadHandler { get; init; }
    /// <summary>The on-device inference backend; defaults to llama.cpp through LLamaSharp.</summary>
    public ILlamaBackend? LlamaBackend { get; init; }
    /// <summary>Reads the old PC app's AI keys and choices; defaults to its secrets file and Java preferences.</summary>
    public Func<LegacyAiValues?>? LegacyAi { get; init; }
    /// <summary>This computer's name on the hub's device list; defaults to its host name.</summary>
    public Func<string>? SyncDeviceName { get; init; }
    /// <summary>Reads one of the old PC app's Java preferences (sync and synced settings); defaults to the real ones.</summary>
    public Func<string, string?>? LegacySyncPreferences { get; init; }
    /// <summary>The clock of the sync scheduler (debounce, timer, back-off).</summary>
    public TimeProvider? SyncTime { get; init; }
    /// <summary>How "Host sync on this computer" opens its hub (port, bind address, address detection).</summary>
    public SyncHostOptions? SyncHost { get; init; }
    /// <summary>The sync engine's clock and hub client.</summary>
    public Sync.Engine.SyncEngineOptions? SyncEngine { get; init; }
}

/// <summary>Startup outcome. <see cref="RecoveredSongs"/> &gt; 0 when songs were rebuilt from the music folder.</summary>
public sealed record LibraryStartupReport(string? BackupFile, int SongCount, int RecoveredSongs, string? Problem);
