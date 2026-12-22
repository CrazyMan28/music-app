using MusicApp.Presentation.Shell;
using NAudio.CoreAudioApi;

namespace MusicApp.WinUI.Services;

/// <summary>
/// Windows' playback devices for "Pause when headphones are unplugged": the default multimedia output
/// (IMMDeviceEnumerator) and its changes (IMMNotificationClient: default device changed, device state
/// changed, device removed), with each endpoint's form factor and bus. Wrapped by
/// <see cref="EndpointAudioDeviceMonitor"/>, which holds the logic. Create it on a thread-pool thread:
/// every call then stays in the multithreaded apartment.
/// </summary>
internal sealed class WindowsAudioEndpointSource : IAudioEndpointSource
{
    /// <summary>PKEY_Device_EnumeratorName: "BTHENUM" for Bluetooth, "USB", "HDAUDIO", ...</summary>
    private static readonly PropertyKey EnumeratorNameKey = new(new Guid("a45c254e-df1c-4efd-8020-67d146a850e0"), 24);

    private readonly MMDeviceEnumerator _enumerator;
    private readonly MMDeviceNotificationClient _notifications;
    /// <summary>One notification at a time, in the order Windows sent them (the thread pool alone would reorder them).</summary>
    private readonly OrderedWorkQueue _events = new(ex => CrashLog.Error("Audio device change could not be handled", ex));
    private int _disposed;

    public WindowsAudioEndpointSource()
    {
        _enumerator = new MMDeviceEnumerator();
        _notifications = _enumerator.CreateNotificationClient(useSynchronizationContext: false);
        _notifications.DefaultDeviceChanged += OnDefaultDeviceChanged;
        _notifications.DeviceStateChanged += OnDeviceStateChanged;
        _notifications.DeviceRemoved += OnDeviceRemoved;
    }

    public event EventHandler<string?>? DefaultOutputChanged;
    public event EventHandler<string>? OutputGone;

    public string? DefaultOutputId()
    {
        if (!_enumerator.TryGetDefaultAudioEndpoint(DataFlow.Render, Role.Multimedia, out var device) || device is null) return null;
        using (device) return device.ID;
    }

    public AudioEndpoint? Describe(string id)
    {
        using var device = _enumerator.GetDevice(id);
        if (device is null) return null;
        var properties = device.Properties;
        int? formFactor = null;
        if (properties.Contains(PropertyKeys.PKEY_AudioEndpoint_FormFactor) &&
            properties[PropertyKeys.PKEY_AudioEndpoint_FormFactor].Value is { } value)
        {
            try { formFactor = Convert.ToInt32(value, System.Globalization.CultureInfo.InvariantCulture); }
            catch (Exception e) when (e is InvalidCastException or FormatException or OverflowException) { }
        }
        var enumerator = properties.Contains(EnumeratorNameKey) ? properties[EnumeratorNameKey].Value as string : null;
        return new AudioEndpoint(device.ID, formFactor, enumerator);
    }

    // Windows calls these on its own thread and must not be kept waiting (or called back from it):
    // hand them, in order, to the thread pool.

    private void OnDefaultDeviceChanged(object? sender, DefaultDeviceChangedEventArgs e)
    {
        if (e.Flow != DataFlow.Render || e.Role != Role.Multimedia) return;
        var id = string.IsNullOrEmpty(e.DeviceId) ? null : e.DeviceId;
        Later(() => DefaultOutputChanged?.Invoke(this, id));
    }

    private void OnDeviceStateChanged(object? sender, DeviceStateChangedEventArgs e)
    {
        if (e.NewState == DeviceState.Active || string.IsNullOrEmpty(e.DeviceId)) return;
        var id = e.DeviceId;
        Later(() => OutputGone?.Invoke(this, id));
    }

    private void OnDeviceRemoved(object? sender, DeviceNotificationEventArgs e)
    {
        if (string.IsNullOrEmpty(e.DeviceId)) return;
        var id = e.DeviceId;
        Later(() => OutputGone?.Invoke(this, id));
    }

    private void Later(Action raise) => _events.Post(() =>
    {
        if (Volatile.Read(ref _disposed) == 1) return;
        raise();
    });

    public void Dispose()
    {
        if (Interlocked.Exchange(ref _disposed, 1) == 1) return;
        _events.Dispose();
        try
        {
            _notifications.DefaultDeviceChanged -= OnDefaultDeviceChanged;
            _notifications.DeviceStateChanged -= OnDeviceStateChanged;
            _notifications.DeviceRemoved -= OnDeviceRemoved;
            _notifications.Dispose();
            _enumerator.Dispose();
        }
        catch (Exception ex)
        {
            CrashLog.Info($"Audio devices already gone at shutdown: {ex.Message}");
        }
    }
}
