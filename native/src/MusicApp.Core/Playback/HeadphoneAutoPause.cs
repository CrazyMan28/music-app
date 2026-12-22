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

public sealed class HeadphoneAutoPause : IDisposable
{
    public HeadphoneAutoPause(IPlaybackController player, IAudioDeviceMonitor monitor, ISettingsStore settings, TimeProvider? time = null) { }
    public bool AutoPaused => false;
    public void Dispose() { }
}
