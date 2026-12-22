using System.Diagnostics;
using MusicApp.Core.Playback;
using MusicApp.Core.Settings;
using NAudio.CoreAudioApi;
using NAudio.CoreAudioApi.Interfaces;

namespace MusicApp.WinUI.Services;

/// <summary>
/// "Pause when another app plays sound": every ~250 ms, off the UI thread, reads the audio sessions of
/// the default playback device (WASAPI), and asks <see cref="OtherAppPauseDecider"/> whether to pause.
/// Follows the default device when it changes (headphones plugged in, Bluetooth connected).
/// </summary>
internal sealed class OtherAppAudioWatcher : IDisposable
{
    private static readonly TimeSpan Interval = TimeSpan.FromMilliseconds(250);

    /// <summary>Below this peak (0..1) a session counts as silent.</summary>
    private const float AudibleLevel = 0.0005f;

    private readonly IPlaybackController _player;
    private readonly ISettingsStore _settings;
    private readonly OtherAppPauseDecider _decider = new(Environment.ProcessId);
    private readonly Dictionary<uint, string> _processNames = [];
    private readonly CancellationTokenSource _stop = new();
    private Task? _loop;
    private volatile bool _deviceChanged = true;

    public OtherAppAudioWatcher(IPlaybackController player, ISettingsStore settings)
    {
        _player = player;
        _settings = settings;
    }

    public void Start() => _loop ??= Task.Factory.StartNew(Run, TaskCreationOptions.LongRunning).Unwrap();

    private async Task Run()
    {
        MMDeviceEnumerator? enumerator = null;
        MMDeviceNotificationClient? notifications = null;
        MMDevice? device = null;
        AudioSessionManager? sessions = null;
        using var timer = new PeriodicTimer(Interval);
        try
        {
            enumerator = new MMDeviceEnumerator();
            notifications = enumerator.CreateNotificationClient(useSynchronizationContext: false);
            notifications.DefaultDeviceChanged += (_, e) =>
            {
                if (e.Flow == DataFlow.Render) _deviceChanged = true;
            };

            while (await timer.WaitForNextTickAsync(_stop.Token).ConfigureAwait(false))
            {
                try
                {
                    if (_deviceChanged || sessions is null)
                    {
                        if (_deviceChanged && device is not null) _decider.OutputDeviceChanged();
                        _deviceChanged = false;
                        sessions?.Dispose();
                        device?.Dispose();
                        sessions = null;
                        device = null;
                        if (!enumerator.TryGetDefaultAudioEndpoint(DataFlow.Render, Role.Multimedia, out device) || device is null) continue;
                        sessions = device.AudioSessionManager;
                    }

                    var snapshot = Snapshot(sessions);
                    var weArePlaying = _player.Current?.IsPlaying ?? false;
                    if (_decider.ShouldPause(snapshot, weArePlaying, _settings.Current.PauseWhenOtherAppPlays))
                    {
                        CrashLog.Info("Another app started playing sound; pausing");
                        _player.Pause();
                    }
                }
                catch (Exception ex) when (ex is not OperationCanceledException)
                {
                    // The device went away mid-read, or audio service restarted: start over next tick.
                    _deviceChanged = true;
                    CrashLog.Info($"Audio session check failed, retrying: {ex.Message}");
                }
            }
        }
        catch (OperationCanceledException)
        {
        }
        catch (Exception ex)
        {
            CrashLog.Error("Pause-when-another-app-plays stopped working", ex);
        }
        finally
        {
            sessions?.Dispose();
            device?.Dispose();
            notifications?.Dispose();
            enumerator?.Dispose();
        }
    }

    private List<AudioSessionSnapshot> Snapshot(AudioSessionManager manager)
    {
        manager.RefreshSessions();
        var all = manager.Sessions;
        var result = new List<AudioSessionSnapshot>(all.Count);
        for (var i = 0; i < all.Count; i++)
        {
            using var session = all[i];
            var pid = session.GetProcessID;
            using var volume = session.SimpleAudioVolume;
            using var meter = session.AudioMeterInformation;
            // Windows' own beeps and notification sounds never pause the music.
            var audible = !session.IsSystemSoundsSession
                          && session.State == AudioSessionState.AudioSessionStateActive
                          && !volume.Mute
                          && volume.Volume > 0
                          && meter.MasterPeakValue > AudibleLevel;
            result.Add(new AudioSessionSnapshot(session.GetSessionInstanceIdentifier, (int)pid, ProcessName(pid), audible));
        }
        return result;
    }

    private string ProcessName(uint pid)
    {
        if (_processNames.TryGetValue(pid, out var name)) return name;
        try
        {
            using var process = Process.GetProcessById((int)pid);
            name = process.ProcessName;
        }
        catch (Exception)
        {
            name = "";
        }
        if (_processNames.Count > 256) _processNames.Clear();
        _processNames[pid] = name;
        return name;
    }

    /// <summary>Never throws.</summary>
    public void Dispose()
    {
        try
        {
            _stop.Cancel();
            _loop?.Wait(TimeSpan.FromSeconds(2));
        }
        catch (Exception ex) when (ex is AggregateException or ObjectDisposedException)
        {
        }
        try
        {
            _stop.Dispose();
        }
        catch (Exception)
        {
        }
    }
}
