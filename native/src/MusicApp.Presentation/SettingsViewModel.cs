using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using MusicApp.Core.Platform;
using MusicApp.Core.Presence;
using MusicApp.Core.Settings;

namespace MusicApp.Presentation;

/// <summary>
/// The Settings screen: Appearance, Playback, Discord, Storage and About. Every toggle saves at once;
/// changes made elsewhere (another screen, the engine) show up here.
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
    private bool _syncing;

    public SettingsViewModel(ISettingsStore settings, IDiscordPresence discord, AppPaths paths, IPlatformShell shell, IUiDispatcher ui, string version)
    {
        _settings = settings;
        _discord = discord;
        _paths = paths;
        _shell = shell;
        _ui = ui;
        VersionText = $"Version {version}";
        DataFolder = paths.DataDirectory;
        SyncFrom(settings.Current);
        UpdateDiscordStatus(discord.Status);
        _settings.Changed += (_, current) => _ui.Post(() => SyncFrom(current));
        _discord.StatusChanged += (_, status) => _ui.Post(() => UpdateDiscordStatus(status));
    }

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

    /// <summary>Connects to Discord if sharing is on, and measures the music folder.</summary>
    public async Task InitializeAsync()
    {
        if (ShareOnDiscord && _discord.Status.State is DiscordState.Off) await SafeAsync(() => _discord.ConnectAsync()).ConfigureAwait(false);
        await RefreshMusicSizeAsync().ConfigureAwait(false);
    }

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

    partial void OnShareOnDiscordChanged(bool value)
    {
        UpdateDiscordStatus(DiscordStatus);
        if (_syncing) return;
        _settings.Update(s => s with { ShareOnDiscord = value });
        _ = value ? SafeAsync(() => _discord.ConnectAsync()) : SafeAsync(() => _discord.DisconnectAsync());
    }

    private void SyncFrom(AppSettings current)
    {
        _syncing = true;
        try
        {
            ThemeIndex = (int)current.Theme;
            PauseWhenOtherAppPlays = current.PauseWhenOtherAppPlays;
            ShareOnDiscord = current.ShareOnDiscord;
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
