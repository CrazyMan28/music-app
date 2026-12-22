using MusicApp.Core.Playback;

namespace MusicApp.Presentation.Shell;

/// <summary>
/// What the OS says about an audio output. <paramref name="FormFactor"/> is Windows' EndpointFormFactor
/// (PKEY_AudioEndpoint_FormFactor), <paramref name="EnumeratorName"/> the bus it hangs off
/// (PKEY_Device_EnumeratorName: HDAUDIO, USB, BTHENUM, ...); either may be unknown.
/// </summary>
public sealed record AudioEndpoint(string Id, int? FormFactor, string? EnumeratorName);

public static class AudioOutputKinds
{
    /// <summary>Headphones, Bluetooth, speakers or another output, from what the OS reports about it.</summary>
    public static AudioOutputKind From(AudioEndpoint? endpoint)
    {
        if (endpoint is null) return AudioOutputKind.Unknown;
        if (endpoint.EnumeratorName?.StartsWith("BTH", StringComparison.OrdinalIgnoreCase) == true ||
            endpoint.Id.Contains("BTHENUM", StringComparison.OrdinalIgnoreCase))
        {
            return AudioOutputKind.Bluetooth;
        }
        return endpoint.FormFactor switch
        {
            1 => AudioOutputKind.Speakers,
            3 or 5 or 6 => AudioOutputKind.Headphones, // headphones, headset, handset
            0 or 2 or 7 or 8 or 9 => AudioOutputKind.Other, // network, line out, S/PDIF, HDMI / DisplayPort
            _ => AudioOutputKind.Unknown,
        };
    }
}

/// <summary>
/// The OS's audio outputs, as plain ids (Windows: IMMDeviceEnumerator + IMMNotificationClient). Events may
/// arrive on any thread.
/// </summary>
public interface IAudioEndpointSource : IDisposable
{
    /// <summary>The output sound goes to now, or null when there is none.</summary>
    string? DefaultOutputId();

    /// <summary>What is known about <paramref name="id"/>, or null if it is gone. May throw if the device disappears meanwhile.</summary>
    AudioEndpoint? Describe(string id);

    /// <summary>The default output changed (the argument is its id, or null for none). May repeat the same id.</summary>
    event EventHandler<string?>? DefaultOutputChanged;

    /// <summary>An output was unplugged, disabled or removed (may be reported more than once).</summary>
    event EventHandler<string>? OutputGone;
}

/// <summary>
/// <see cref="IAudioDeviceMonitor"/> over an <see cref="IAudioEndpointSource"/>: follows the output in use
/// (read again on each report, which may be late), drops repeated reports, and reports it going away once. Thread-safe.
/// </summary>
public sealed class EndpointAudioDeviceMonitor : IAudioDeviceMonitor
{
    private readonly IAudioEndpointSource _source;
    private readonly Lock _gate = new();
    /// <summary>Handles one default-output report at a time, so two can't leave an older device as the current one.</summary>
    private readonly Lock _order = new();
    private string? _currentId;
    private AudioOutputKind _currentKind;
    private bool _goneReported;
    private bool _disposed;

    public EndpointAudioDeviceMonitor(IAudioEndpointSource source)
    {
        _source = source;
        _currentId = SafeDefaultId();
        _currentKind = KindOf(_currentId);
        _source.DefaultOutputChanged += OnDefaultChanged;
        _source.OutputGone += OnGone;
    }

    public AudioOutputKind CurrentKind { get { lock (_gate) return _currentKind; } }

    public event EventHandler<AudioOutputKind>? DefaultOutputChanged;
    public event EventHandler<AudioOutputKind>? OutputRemoved;

    private void OnDefaultChanged(object? sender, string? reported)
    {
        // Reports can come late or out of order: what counts is the default output now, not the one reported.
        lock (_order)
        {
            string? id;
            try { id = _source.DefaultOutputId(); }
            catch (Exception) { id = reported; }
            lock (_gate)
            {
                if (_disposed || string.Equals(id, _currentId, StringComparison.OrdinalIgnoreCase)) return;
            }
            var kind = KindOf(id);
            lock (_gate)
            {
                if (_disposed) return;
                _currentId = id;
                _currentKind = kind;
                _goneReported = false;
            }
            DefaultOutputChanged?.Invoke(this, kind);
        }
    }

    private void OnGone(object? sender, string id)
    {
        AudioOutputKind kind;
        lock (_gate)
        {
            if (_disposed || _goneReported || !string.Equals(id, _currentId, StringComparison.OrdinalIgnoreCase)) return;
            _goneReported = true;
            kind = _currentKind;
        }
        OutputRemoved?.Invoke(this, kind);
    }

    private string? SafeDefaultId()
    {
        try { return _source.DefaultOutputId(); }
        catch (Exception) { return null; }
    }

    private AudioOutputKind KindOf(string? id)
    {
        if (id is null) return AudioOutputKind.Unknown;
        try { return AudioOutputKinds.From(_source.Describe(id)); }
        catch (Exception) { return AudioOutputKind.Unknown; }
    }

    public void Dispose()
    {
        lock (_gate)
        {
            if (_disposed) return;
            _disposed = true;
        }
        _source.DefaultOutputChanged -= OnDefaultChanged;
        _source.OutputGone -= OnGone;
        _source.Dispose();
    }
}
