using MusicApp.Core.Settings;

namespace MusicApp.Core.Playback;

/// <summary>What kind of device the sound comes out of.</summary>
public enum AudioOutputKind { Unknown, Speakers, Headphones, Bluetooth, Other }

/// <summary>
/// The operating system's audio outputs. Windows: IMMNotificationClient (default render device changed,
/// device state changed/removed) with the endpoint's form factor; Linux: PipeWire/PulseAudio sink and
/// port changes. Events may arrive on any thread.
/// </summary>
public interface IAudioDeviceMonitor : IDisposable
{
    /// <summary>The kind of the output in use now.</summary>
    AudioOutputKind CurrentKind { get; }

    /// <summary>The output in use changed; the argument is the new one's kind.</summary>
    event EventHandler<AudioOutputKind>? DefaultOutputChanged;

    /// <summary>The output in use was unplugged or disconnected; the argument is its kind. Usually followed by <see cref="DefaultOutputChanged"/>.</summary>
    event EventHandler<AudioOutputKind>? OutputRemoved;
}

/// <summary>
/// Pauses when the sound would otherwise move somewhere public: the output in use disappears (headphones
/// unplugged, Bluetooth off, a monitor's HDMI audio gone), or the output switches from headphones or
/// Bluetooth to speakers. With <see cref="AppSettings.ResumeWhenHeadphonesReconnect"/> it plays on when
/// headphones or Bluetooth come back within the window, but only if it paused and the user has not pressed
/// Play since; it never resumes into speakers. Thread-safe.
/// </summary>
public sealed class HeadphoneAutoPause : IDisposable
{
    private readonly IPlaybackController _player;
    private readonly IAudioDeviceMonitor _monitor;
    private readonly ISettingsStore _settings;
    private readonly TimeProvider _time;
    private readonly Lock _gate = new();
    private AudioOutputKind _kind;
    private DateTimeOffset? _autoPausedAt;
    private bool _pausing;
    private bool _disposed;

    public HeadphoneAutoPause(IPlaybackController player, IAudioDeviceMonitor monitor, ISettingsStore settings, TimeProvider? time = null)
    {
        _player = player;
        _monitor = monitor;
        _settings = settings;
        _time = time ?? TimeProvider.System;
        _kind = monitor.CurrentKind;
        _monitor.DefaultOutputChanged += OnDefaultChanged;
        _monitor.OutputRemoved += OnRemoved;
        _player.Changed += OnPlayerChanged;
    }

    /// <summary>This paused the music and may resume it.</summary>
    public bool AutoPaused { get { lock (_gate) return _autoPausedAt is not null; } }

    public static bool IsPersonal(AudioOutputKind kind) => kind is AudioOutputKind.Headphones or AudioOutputKind.Bluetooth;

    private void OnRemoved(object? sender, AudioOutputKind kind) => PauseIfPlaying();

    private void OnDefaultChanged(object? sender, AudioOutputKind kind)
    {
        AudioOutputKind old;
        DateTimeOffset? pausedAt;
        lock (_gate)
        {
            if (_disposed) return;
            old = _kind;
            _kind = kind;
            pausedAt = _autoPausedAt;
        }
        if (IsPersonal(old) && !IsPersonal(kind))
        {
            PauseIfPlaying();
            return;
        }
        if (!IsPersonal(kind) || pausedAt is null) return;
        lock (_gate) _autoPausedAt = null;
        var s = _settings.Current;
        var window = TimeSpan.FromSeconds(Math.Max(0, s.ResumeWhenHeadphonesReconnectSeconds));
        if (s.ResumeWhenHeadphonesReconnect && _time.GetUtcNow() - pausedAt.Value <= window && _player.Current is { IsPlaying: false })
            _player.Play();
    }

    private void PauseIfPlaying()
    {
        if (_disposed || !_settings.Current.PauseWhenHeadphonesUnplugged) return;
        if (_player.Current is not { IsPlaying: true }) return;
        lock (_gate)
        {
            _pausing = true;
            _autoPausedAt = _time.GetUtcNow();
        }
        try
        {
            _player.Pause();
        }
        finally
        {
            lock (_gate) _pausing = false;
        }
    }

    private void OnPlayerChanged(object? sender, EventArgs e)
    {
        lock (_gate)
        {
            if (_pausing || _autoPausedAt is null) return;
        }
        // The user pressed Play (on the speakers): they chose; don't resume later on their behalf.
        if (_player.Current is not { IsPlaying: false }) lock (_gate) _autoPausedAt = null;
    }

    public void Dispose()
    {
        lock (_gate)
        {
            if (_disposed) return;
            _disposed = true;
        }
        _monitor.DefaultOutputChanged -= OnDefaultChanged;
        _monitor.OutputRemoved -= OnRemoved;
        _player.Changed -= OnPlayerChanged;
    }
}
