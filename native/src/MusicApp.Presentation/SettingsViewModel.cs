using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using MusicApp.Core.Platform;
using MusicApp.Core.Playback;
using MusicApp.Core.Presence;
using MusicApp.Core.Settings;
using MusicApp.Presentation.Shell;

namespace MusicApp.Presentation;

/// <summary>
/// The Settings screen: Appearance, Playback, Window, Keyboard shortcuts, Discord, Storage and About.
/// Every toggle saves at once; changes made elsewhere (another screen, the engine) show up here.
/// </summary>
public sealed partial class SettingsViewModel : ObservableObject
{
    /// <summary>Third-party licenses of everything the PC app ships.</summary>
    public const string LicensesUri = "https://github.com/CrazyMan28/music-app/blob/main/native/THIRD-PARTY-NOTICES.md";

    private readonly ISettingsStore _settings;
    private readonly IDiscordPresence _discord;
    private readonly AppPaths _paths;
    private readonly IPlatformShell _shell;
    private readonly IUiDispatcher _ui;
    private readonly IPlaybackController? _player;
    private bool _syncing;

    /// <param name="player">For the Discord card preview; without it the preview stays empty.</param>
    /// <param name="crossfadeSupported">The audio output can overlap songs (<see cref="ICrossfadeAudioOutput"/>); otherwise the setting is hidden.</param>
    /// <param name="shortcuts">The keys listed under Keyboard shortcuts; <see cref="ShortcutMap.Default"/> when null.</param>
    public SettingsViewModel(
        ISettingsStore settings, IDiscordPresence discord, AppPaths paths, IPlatformShell shell, IUiDispatcher ui, string version,
        IPlaybackController? player = null, bool crossfadeSupported = false, ShortcutMap? shortcuts = null)
    {
        _settings = settings;
        _discord = discord;
        _paths = paths;
        _shell = shell;
        _ui = ui;
        _player = player;
        CrossfadeSupported = crossfadeSupported;
        Shortcuts = ShortcutList.Rows(shortcuts ?? ShortcutMap.Default);
        VersionText = $"Version {version}";
        DataFolder = paths.DataDirectory;
        SyncFrom(settings.Current);
        UpdateDiscordStatus(discord.Status);
        UpdateDiscordPreview();
        _settings.Changed += (_, current) => _ui.Post(() => SyncFrom(current));
        _discord.StatusChanged += (_, status) => _ui.Post(() => UpdateDiscordStatus(status));
        if (_player is not null) _player.Changed += (_, _) => _ui.Post(UpdateDiscordPreview);
    }

    /// <summary>The choices for "Resume when they're reconnected within".</summary>
    public IReadOnlyList<ReconnectWindowChoice> ReconnectWindowChoices { get; } =
    [
        new(10, "10 seconds"),
        new(30, "30 seconds"),
        new(60, "1 minute"),
        new(120, "2 minutes"),
        new(300, "5 minutes"),
    ];

    // Playback

    [ObservableProperty]
    public partial bool ResumePlaybackOnStart { get; set; }

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(CanResumeWhenHeadphonesReconnect))]
    public partial bool PauseWhenHeadphonesUnplugged { get; set; }

    [ObservableProperty]
    public partial bool ResumeWhenHeadphonesReconnect { get; set; }

    /// <summary>Resuming only makes sense when unplugging pauses.</summary>
    public bool CanResumeWhenHeadphonesReconnect => PauseWhenHeadphonesUnplugged;

    [ObservableProperty]
    public partial int ResumeWhenHeadphonesReconnectSeconds { get; set; }

    /// <summary>The <see cref="ReconnectWindowChoices"/> entry closest to <see cref="ResumeWhenHeadphonesReconnectSeconds"/>.</summary>
    [ObservableProperty]
    public partial int ReconnectWindowIndex { get; set; }

    [ObservableProperty]
    public partial bool NormalizeVolume { get; set; }

    public bool CrossfadeSupported { get; }

    /// <summary>0 (off) .. <see cref="Crossfade.MaxSeconds"/>.</summary>
    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(CrossfadeText))]
    public partial int CrossfadeSeconds { get; set; }

    public string CrossfadeText => CrossfadeSeconds <= 0 ? "Off" : $"{CrossfadeSeconds} s";

    // Window

    [ObservableProperty]
    public partial bool CloseToTray { get; set; }

    // Keyboard shortcuts

    public IReadOnlyList<ShortcutRow> Shortcuts { get; }

    // The Discord card preview: what others see on your profile.

    [ObservableProperty]
    public partial bool HasDiscordPreview { get; private set; }

    [ObservableProperty]
    public partial string DiscordPreviewHeading { get; private set; } = "";

    [ObservableProperty]
    public partial string DiscordPreviewTitle { get; private set; } = "";

    [ObservableProperty]
    public partial string DiscordPreviewState { get; private set; } = "";

    [ObservableProperty]
    public partial string? DiscordPreviewArtworkUrl { get; private set; }

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(HasDiscordPreviewButton))]
    public partial string? DiscordPreviewButton { get; private set; }

    public bool HasDiscordPreviewButton => DiscordPreviewButton is not null;

    /// <summary>The whole card in one line (also its accessible name).</summary>
    [ObservableProperty]
    public partial string DiscordPreviewText { get; private set; } = NoPreview;

    private const string NoPreview = "Play a song to see how your Discord profile will look.";
    private const string ListenButton = "Listen on YouTube Music";

    /// <summary>0 = Use Windows setting, 1 = Light, 2 = Dark (the order of <see cref="ThemeChoice"/>).</summary>
    [ObservableProperty]
    public partial int ThemeIndex { get; set; }

    [ObservableProperty]
    public partial bool PauseWhenOtherAppPlays { get; set; }

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(CanConnectDiscord))]
    [NotifyCanExecuteChangedFor(nameof(ConnectDiscordCommand))]
    public partial bool ShareOnDiscord { get; set; }

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(CanConnectDiscord), nameof(ConnectButtonText), nameof(IsDiscordConnected))]
    [NotifyCanExecuteChangedFor(nameof(ConnectDiscordCommand))]
    public partial DiscordStatus DiscordStatus { get; private set; } = new(DiscordState.Off);

    [ObservableProperty]
    public partial string DiscordStatusText { get; private set; } = "";

    public bool IsDiscordConnected => ShareOnDiscord && DiscordStatus.State == DiscordState.Connected;

    public bool CanConnectDiscord => ShareOnDiscord && DiscordStatus.State != DiscordState.Connecting;

    public string ConnectButtonText => DiscordStatus.State switch
    {
        DiscordState.Connected => "Reconnect",
        DiscordState.DiscordNotRunning or DiscordState.Problem => "Retry",
        DiscordState.Connecting => "Connecting…",
        _ => "Connect",
    };

    public string DataFolder { get; }

    [ObservableProperty]
    public partial string MusicSizeText { get; private set; } = "Calculating…";

    public string VersionText { get; }

    /// <summary>Measures the music folder. (The engine connects to Discord when sharing is on.)</summary>
    public Task InitializeAsync() => RefreshMusicSizeAsync();

    public async Task RefreshMusicSizeAsync()
    {
        var bytes = await Task.Run(() => FolderSize(_paths.MusicDirectory)).ConfigureAwait(false);
        await _ui.InvokeAsync(() => MusicSizeText = Format.Size(bytes)).ConfigureAwait(false);
    }

    [RelayCommand(CanExecute = nameof(CanConnectDiscord))]
    private Task ConnectDiscordAsync() => SafeAsync(() => _discord.ConnectAsync());

    [RelayCommand]
    private void OpenDataFolder() => _shell.OpenFolder(DataFolder);

    [RelayCommand]
    private void OpenLicenses() => _shell.OpenUri(LicensesUri);

    partial void OnThemeIndexChanged(int value)
    {
        if (_syncing || value is < 0 or > 2) return;
        _settings.Update(s => s with { Theme = (ThemeChoice)value });
    }

    partial void OnPauseWhenOtherAppPlaysChanged(bool value)
    {
        if (!_syncing) _settings.Update(s => s with { PauseWhenOtherAppPlays = value });
    }

    /// <summary>Only saves: the engine's presence controller connects or disconnects when the setting changes.</summary>
    partial void OnShareOnDiscordChanged(bool value)
    {
        UpdateDiscordStatus(DiscordStatus);
        if (!_syncing) _settings.Update(s => s with { ShareOnDiscord = value });
    }

    partial void OnResumePlaybackOnStartChanged(bool value)
    {
        if (!_syncing) _settings.Update(s => s with { ResumePlaybackOnStart = value });
    }

    partial void OnPauseWhenHeadphonesUnpluggedChanged(bool value)
    {
        if (!_syncing) _settings.Update(s => s with { PauseWhenHeadphonesUnplugged = value });
    }

    partial void OnResumeWhenHeadphonesReconnectChanged(bool value)
    {
        if (!_syncing) _settings.Update(s => s with { ResumeWhenHeadphonesReconnect = value });
    }

    partial void OnResumeWhenHeadphonesReconnectSecondsChanged(int value)
    {
        var wasSyncing = _syncing;
        _syncing = true;
        try { ReconnectWindowIndex = ClosestReconnectWindow(value); }
        finally { _syncing = wasSyncing; }
        if (!_syncing) _settings.Update(s => s with { ResumeWhenHeadphonesReconnectSeconds = Math.Max(1, value) });
    }

    partial void OnReconnectWindowIndexChanged(int value)
    {
        if (_syncing || value < 0 || value >= ReconnectWindowChoices.Count) return;
        ResumeWhenHeadphonesReconnectSeconds = ReconnectWindowChoices[value].Seconds;
    }

    partial void OnNormalizeVolumeChanged(bool value)
    {
        if (!_syncing) _settings.Update(s => s with { NormalizeVolume = value });
    }

    partial void OnCrossfadeSecondsChanged(int value)
    {
        var clamped = Math.Clamp(value, 0, Crossfade.MaxSeconds);
        if (clamped != value)
        {
            CrossfadeSeconds = clamped; // saves through the nested change
            return;
        }
        if (!_syncing) _settings.Update(s => s with { CrossfadeSeconds = clamped });
    }

    partial void OnCloseToTrayChanged(bool value)
    {
        if (!_syncing) _settings.Update(s => s with { CloseToTray = value });
    }

    private int ClosestReconnectWindow(int seconds)
    {
        var best = 0;
        for (var i = 1; i < ReconnectWindowChoices.Count; i++)
        {
            if (Math.Abs(ReconnectWindowChoices[i].Seconds - seconds) < Math.Abs(ReconnectWindowChoices[best].Seconds - seconds)) best = i;
        }
        return best;
    }

    private void UpdateDiscordPreview()
    {
        var activity = PresenceMapper.Map(_player?.Current, DateTimeOffset.UtcNow);
        HasDiscordPreview = activity is not null;
        if (activity is null)
        {
            DiscordPreviewHeading = DiscordPreviewTitle = DiscordPreviewState = "";
            DiscordPreviewArtworkUrl = null;
            DiscordPreviewButton = null;
            DiscordPreviewText = NoPreview;
            return;
        }
        DiscordPreviewHeading = $"Listening to {activity.Title}";
        DiscordPreviewTitle = activity.Title;
        DiscordPreviewState = activity.Artist;
        DiscordPreviewArtworkUrl = activity.ArtworkUrl;
        DiscordPreviewButton = activity.ListenUrl is null ? null : ListenButton;
        DiscordPreviewText = DiscordPreviewButton is null
            ? $"{DiscordPreviewHeading} · {DiscordPreviewState}"
            : $"{DiscordPreviewHeading} · {DiscordPreviewState} · button: {DiscordPreviewButton}";
    }

    private void SyncFrom(AppSettings current)
    {
        _syncing = true;
        try
        {
            ThemeIndex = (int)current.Theme;
            PauseWhenOtherAppPlays = current.PauseWhenOtherAppPlays;
            ShareOnDiscord = current.ShareOnDiscord;
            ResumePlaybackOnStart = current.ResumePlaybackOnStart;
            PauseWhenHeadphonesUnplugged = current.PauseWhenHeadphonesUnplugged;
            ResumeWhenHeadphonesReconnect = current.ResumeWhenHeadphonesReconnect;
            ResumeWhenHeadphonesReconnectSeconds = current.ResumeWhenHeadphonesReconnectSeconds;
            ReconnectWindowIndex = ClosestReconnectWindow(current.ResumeWhenHeadphonesReconnectSeconds);
            NormalizeVolume = current.NormalizeVolume;
            CrossfadeSeconds = Math.Clamp(current.CrossfadeSeconds, 0, Crossfade.MaxSeconds);
            CloseToTray = current.CloseToTray;
        }
        finally
        {
            _syncing = false;
        }
    }

    private void UpdateDiscordStatus(DiscordStatus status)
    {
        DiscordStatus = status;
        DiscordStatusText = !ShareOnDiscord
            ? "Not sharing"
            : status.State switch
            {
                DiscordState.Connecting => "Connecting to Discord…",
                DiscordState.Connected when !string.IsNullOrWhiteSpace(status.UserName) => $"Connected as {status.UserName}",
                DiscordState.Connected => "Connected",
                DiscordState.DiscordNotRunning => "Discord isn't running. Open the Discord app, then select Retry.",
                DiscordState.Problem => $"Couldn't connect to Discord: {status.Message ?? "unknown problem"}",
                _ => "Not connected",
            };
        OnPropertyChanged(nameof(IsDiscordConnected));
    }

    /// <summary>Discord problems are reported through <see cref="IDiscordPresence.StatusChanged"/>, never thrown at the UI.</summary>
    private static async Task SafeAsync(Func<Task> action)
    {
        try { await action().ConfigureAwait(false); }
        catch (Exception) { /* the status text shows what went wrong */ }
    }

    private static long FolderSize(string path)
    {
        if (!Directory.Exists(path)) return 0;
        long total = 0;
        var options = new EnumerationOptions { RecurseSubdirectories = true, IgnoreInaccessible = true, AttributesToSkip = FileAttributes.ReparsePoint };
        foreach (var file in new DirectoryInfo(path).EnumerateFiles("*", options))
        {
            try { total += file.Length; }
            catch (IOException) { }
        }
        return total;
    }
}

/// <summary>A choice of how long after unplugging the music may resume by itself.</summary>
public sealed record ReconnectWindowChoice(int Seconds, string Label);
