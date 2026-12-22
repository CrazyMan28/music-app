using MusicApp.Core.Library;
using MusicApp.Core.Platform;
using MusicApp.Core.Settings;
using MusicApp.Core.Sync.Engine;

namespace MusicApp.Core.Sync;

/// <summary>The hub this device is paired with, as the sync screen shows it (no credentials).</summary>
/// <param name="Kind"><see cref="HubKind.Pc"/> (a computer hosting) or <see cref="HubKind.Relay"/> (a server).</param>
/// <param name="IsThisComputer">This computer hosts the hub itself.</param>
public sealed record SyncHubInfo(string Name, string Kind, bool IsThisComputer);

/// <summary>Everything the sync screen shows.</summary>
public sealed record SyncStatus
{
    /// <summary>False when sync cannot run on this library (it was opened read-only); <see cref="UnavailableReason"/> says why.</summary>
    public bool Available { get; init; } = true;
    public string? UnavailableReason { get; init; }

    /// <summary>The paired hub, or null when sync is not set up.</summary>
    public SyncHubInfo? Hub { get; init; }

    public bool Running { get; init; }

    /// <summary>What a running pass is doing ("Receiving changes", "Uploading &lt;title&gt;"), for the status line.</summary>
    public string? Phase { get; init; }

    /// <summary>Epoch milliseconds of the last pass that worked.</summary>
    public long? LastSuccessAt { get; init; }

    /// <summary>How the last pass ended: Offline, Revoked (pair again) and Failed carry what to show.</summary>
    public SyncOutcome? LastOutcome { get; init; }

    /// <summary>Songs whose audio has not arrived yet.</summary>
    public int WaitingForAudio { get; init; }

    /// <summary>How far this computer's clock is from the hub's, when known (a warning above a minute or so helps).</summary>
    public long? ClockSkewMs { get; init; }

    public bool AutoSync { get; init; } = true;

    /// <summary>"Host sync on this computer".</summary>
    public HostState Host { get; init; } = new();

    /// <summary>The pairing link on screen (draw it with <see cref="QrCode.Encode"/>, or use <see cref="PairingOffer.Qr"/>); null when none.</summary>
    public string? PairingQrPayload => Host.Offer?.Link;

    /// <summary>Everything but the pairing link, which must not reach a log.</summary>
    private bool PrintMembers(System.Text.StringBuilder builder)
    {
        builder.Append(System.Globalization.CultureInfo.InvariantCulture,
            $"Available = {Available}, UnavailableReason = {UnavailableReason}, Hub = {Hub}, Running = {Running}, Phase = {Phase}, ")
            .Append(System.Globalization.CultureInfo.InvariantCulture,
            $"LastSuccessAt = {LastSuccessAt}, LastOutcome = {LastOutcome}, WaitingForAudio = {WaitingForAudio}, ClockSkewMs = {ClockSkewMs}, ")
            .Append(System.Globalization.CultureInfo.InvariantCulture,
            $"AutoSync = {AutoSync}, Host = {Host}, PairingQrPayload = {(PairingQrPayload == null ? "" : "<redacted>")}");
        return true;
    }
}

/// <summary>Sync with the user's phone and other computers (the old PC app's sync screen and hosting, same hubs and data).</summary>
public interface ISyncService
{
    SyncStatus Status { get; }

    /// <summary>Raised on any change of <see cref="Status"/>, on a background thread: marshal to the UI thread.</summary>
    event EventHandler<SyncStatus>? Changed;

    /// <summary>Pairs with the hub in a pairing link (scanned or pasted), then syncs.</summary>
    Task<PairResult> PairAsync(string linkText, CancellationToken ct = default);

    /// <summary>Forgets the hub (on the host, switches hosting off). The library stays exactly as it is.</summary>
    Task UnpairAsync(CancellationToken ct = default);

    /// <summary>Starts a pass soon, whatever the auto-sync setting or back-off. Returns at once.</summary>
    void SyncNow();

    /// <summary>Runs one pass now and returns how it went. A pass already running (after pairing, a change or the timer) finishes first; the summary counts only this pass.</summary>
    Task<SyncOutcome> SyncNowAsync(CancellationToken ct = default);

    void SetAutoSync(bool enabled);

    /// <summary>Switches "Host sync on this computer" on or off (remembered).</summary>
    Task SetHostingAsync(bool enabled);

    /// <summary>Shows a new single-use pairing code (withdrawing the previous one).</summary>
    Task ShowPairingCodeAsync();

    /// <summary>Withdraws the code on screen.</summary>
    Task HidePairingCodeAsync();

    /// <summary>Removes a paired device from this computer's hub (not this computer itself).</summary>
    Task RevokeDeviceAsync(string deviceId);

    /// <summary>Re-reads the hub's devices and notices a code being used or expiring; call every few seconds while the host section is visible.</summary>
    Task RefreshHostAsync();

    /// <summary>Completes once hosting the user left on has started (or failed) after launch.</summary>
    Task WhenStartedAsync();
}

/// <summary>Replaceable parts of <see cref="SyncService"/> (see <see cref="CoreServicesOptions"/>).</summary>
public sealed record SyncServiceOptions
{
    public Func<string>? DeviceName { get; init; }
    public Func<string, string?>? LegacyPreferences { get; init; }
    public TimeProvider? Time { get; init; }
    public SyncHostOptions? Host { get; init; }
    public SyncEngineOptions? Engine { get; init; }
}

/// <summary>
/// Sync wired together over the app's library: the engine on the library database, the coordinator
/// that runs it, hosting, synced preferences and the credentials in the secret store.
/// </summary>
public sealed class SyncService : ISyncService, IAsyncDisposable
{
    public const string BadLink = "That doesn't look like a MusicApp pairing link. Scan the QR code on the host again, or copy the whole link.";

    private readonly SqliteLibraryStore _library;
    private readonly ISettingsStore _settings;
    private readonly Func<string> _deviceName;
    private readonly string? _legacyAutoSync;
    private readonly SyncEngine? _engine;
    private readonly SyncCoordinator? _coordinator;
    private readonly SyncHostController? _host;
    private readonly NativeSyncedPreferences? _preferences;
    private readonly string? _unavailable;
    private readonly Task _started = Task.CompletedTask;
    private readonly CancellationTokenSource _stop = new();
    private bool? _lastAutoSync;
    private int _disposed;

    private SyncService(SqliteLibraryStore library, AppPaths paths, ISettingsStore settings, ISecretStore secrets, SyncServiceOptions options)
    {
        _library = library;
        _settings = settings;
        _deviceName = options.DeviceName ?? (() => SyncHostController.DeviceName());
        var legacy = options.LegacyPreferences ?? (key => LegacyJavaPreferences.ReadString(
            OperatingSystem.IsWindows() ? OsKind.Windows : OsKind.Linux, Environment.GetFolderPath(Environment.SpecialFolder.UserProfile), key));
        if (library.IsReadOnly)
        {
            _unavailable = $"Sync is off while the library can't be changed. {library.Problem}".TrimEnd();
            return;
        }
        _legacyAutoSync = settings.Current.AutoSync == null ? legacy("sync_auto") : null;
        var legacyHosting = settings.Current.SyncHostEnabled == null ? legacy("sync_host_enabled") : null;
        _lastAutoSync = AutoSync;

        _preferences = new NativeSyncedPreferences(settings, Path.Combine(paths.DataDirectory, "synced-preferences.json"), legacy);
        var credentials = new SecretSyncCredentialStore(secrets, paths.SecretsDirectory);
        _engine = new SyncEngine(library, credentials, _preferences, paths.MusicDirectory, options.Engine);
        _coordinator = new SyncCoordinator(_engine, () => AutoSync, options.Time);
        _host = new SyncHostController(
            _engine,
            _coordinator.SyncNow,
            loadEnabled: () => settings.Current.SyncHostEnabled ?? string.Equals(legacyHosting, "true", StringComparison.OrdinalIgnoreCase),
            saveEnabled: enabled => settings.Update(s => s with { SyncHostEnabled = enabled }),
            Path.Combine(paths.DataDirectory, "hub"),
            paths.MusicDirectory,
            _deviceName,
            options.Host);

        library.Changed += OnLocalChange;
        _preferences.Changed += OnLocalChange;
        settings.Changed += OnSettingsChanged;
        _engine.StateChanged += OnAnyChange;
        _engine.ConnectionChanged += OnAnyChange;
        _host.StateChanged += OnAnyChange;
        _coordinator.Start();
        // Hosting the user left on comes back; opening the hub reads files, so not on the caller's thread.
        _started = Task.Run(_host.StartIfEnabledAsync);
    }

    /// <summary>Chats or messages from other devices were written (or removed); the chat store does not see those writes.</summary>
    internal event EventHandler? ChatsArrived
    {
        add { if (_engine != null) _engine.ChatsArrived += value; }
        remove { if (_engine != null) _engine.ChatsArrived -= value; }
    }

    internal static SyncService Create(SqliteLibraryStore library, AppPaths paths, ISettingsStore settings, ISecretStore secrets, SyncServiceOptions? options = null) =>
        new(library, paths, settings, secrets, options ?? new SyncServiceOptions());

    public event EventHandler<SyncStatus>? Changed;

    private bool AutoSync => _settings.Current.AutoSync ?? !string.Equals(_legacyAutoSync, "false", StringComparison.OrdinalIgnoreCase);

    public SyncStatus Status
    {
        get
        {
            if (_engine == null || _host == null) return new SyncStatus { Available = false, UnavailableReason = _unavailable, AutoSync = false };
            var state = _engine.State;
            var connection = _engine.Connection;
            var summary = (state.LastOutcome as SyncOutcome.Success)?.Summary;
            return new SyncStatus
            {
                Hub = connection is null ? null : new SyncHubInfo(connection.Name, connection.Kind, connection.IsLocalHost),
                Running = state.Running,
                Phase = state.Phase,
                LastSuccessAt = state.LastSuccessAt,
                LastOutcome = state.LastOutcome,
                WaitingForAudio = summary?.WaitingForAudio ?? 0,
                ClockSkewMs = summary?.ClockSkewMs,
                AutoSync = AutoSync,
                Host = _host.State,
            };
        }
    }

    public async Task<PairResult> PairAsync(string linkText, CancellationToken ct = default)
    {
        if (_engine == null || _coordinator == null) return new PairResult.Failure(_unavailable ?? "Sync is not available.");
        if (_engine.Connection is { } current)
            return new PairResult.Failure($"This device is already connected to \"{current.Name}\". Disconnect from it first.");
        if (PairingLink.TryParse((linkText ?? "").Trim()) is not { } link) return new PairResult.Failure(BadLink);
        // Asking for the host name can block for seconds when it does not resolve: never on the UI thread.
        using var linked = CancellationTokenSource.CreateLinkedTokenSource(ct, _stop.Token);
        var name = await Task.Run(_deviceName, linked.Token).ConfigureAwait(false);
        var result = await _engine.PairAsync(link, name, OperatingSystem.IsWindows() ? "windows" : "linux", linked.Token).ConfigureAwait(false);
        if (result is PairResult.Success) _coordinator.SyncNow();
        return result;
    }

    public async Task UnpairAsync(CancellationToken ct = default)
    {
        if (_engine == null || _host == null) return;
        if (_engine.Connection is { IsLocalHost: true }) await _host.SetEnabledAsync(false).ConfigureAwait(false);
        else await _engine.DisconnectAsync(tellHub: true, ct).ConfigureAwait(false);
    }

    public void SyncNow() => _coordinator?.SyncNow();

    public async Task<SyncOutcome> SyncNowAsync(CancellationToken ct = default)
    {
        if (_engine == null || Volatile.Read(ref _disposed) == 1) return new SyncOutcome.NotConnected();
        using var linked = CancellationTokenSource.CreateLinkedTokenSource(ct, _stop.Token);
        return await _engine.RunOnceAsync(linked.Token).ConfigureAwait(false);
    }

    public void SetAutoSync(bool enabled)
    {
        if (_engine == null) return;
        _settings.Update(s => s with { AutoSync = enabled });
    }

    public Task SetHostingAsync(bool enabled) => _host?.SetEnabledAsync(enabled) ?? Task.CompletedTask;
    public Task ShowPairingCodeAsync() => _host?.ShowPairingCodeAsync() ?? Task.CompletedTask;
    public Task HidePairingCodeAsync() => _host?.HidePairingCodeAsync() ?? Task.CompletedTask;
    public Task RevokeDeviceAsync(string deviceId) => _host?.RevokeAsync(deviceId) ?? Task.CompletedTask;
    public Task RefreshHostAsync() => _host?.RefreshAsync() ?? Task.CompletedTask;
    public Task WhenStartedAsync() => _started;

    /// <summary>Something synced changed outside the library's own store (the chat and label tables): sync once it settles.</summary>
    internal void NotifyLocalChange() => _coordinator?.NotifyLocalChange();

    private void OnLocalChange(object? sender, EventArgs e) => _coordinator?.NotifyLocalChange();

    private void OnSettingsChanged(object? sender, AppSettings now)
    {
        var auto = AutoSync;
        if (auto == _lastAutoSync) return;
        _lastAutoSync = auto;
        _coordinator?.NotifyAutoSyncChanged();
        Raise();
    }

    private void OnAnyChange<T>(object? sender, T e) => Raise();

    private void Raise()
    {
        if (Volatile.Read(ref _disposed) == 1) return;
        Changed?.Invoke(this, Status);
    }

    /// <summary>Stops the timers and a running pass, closes the hub (hosting stays on for next launch) and waits until nothing touches the library.</summary>
    public async ValueTask DisposeAsync()
    {
        if (Interlocked.Exchange(ref _disposed, 1) == 1) return;
        if (_engine == null || _coordinator == null || _host == null || _preferences == null) return;
        _library.Changed -= OnLocalChange;
        _preferences.Changed -= OnLocalChange;
        _settings.Changed -= OnSettingsChanged;
        _engine.StateChanged -= OnAnyChange;
        _engine.ConnectionChanged -= OnAnyChange;
        _host.StateChanged -= OnAnyChange;
        await _stop.CancelAsync().ConfigureAwait(false);
        await _coordinator.DisposeAsync().ConfigureAwait(false);
        try { await _started.ConfigureAwait(false); }
        catch (Exception e) when (e is not OutOfMemoryException) { }
        await _host.DisposeAsync().ConfigureAwait(false);
        await _engine.WhenIdleAsync().ConfigureAwait(false);
        _engine.Dispose();
        _preferences.Dispose();
        _stop.Dispose();
    }
}
