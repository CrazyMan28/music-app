using MusicApp.Core.Playback;

namespace MusicApp.Core.Tests.Fakes;

/// <summary>The OS audio devices, driven by the test: plug and unplug headphones.</summary>
public sealed class FakeAudioDeviceMonitor(AudioOutputKind current = AudioOutputKind.Speakers) : IAudioDeviceMonitor
{
    public event EventHandler<AudioOutputKind>? DefaultOutputChanged;
    public event EventHandler<AudioOutputKind>? OutputRemoved;

    public AudioOutputKind CurrentKind { get; private set; } = current;
    public bool HasListeners => DefaultOutputChanged is not null || OutputRemoved is not null;
    public bool Disposed { get; private set; }

    public void SwitchTo(AudioOutputKind kind)
    {
        CurrentKind = kind;
        DefaultOutputChanged?.Invoke(this, kind);
    }

    /// <summary>The device in use goes away; the OS then falls back to <paramref name="fallback"/>.</summary>
    public void Unplug(AudioOutputKind fallback = AudioOutputKind.Speakers)
    {
        var removed = CurrentKind;
        OutputRemoved?.Invoke(this, removed);
        SwitchTo(fallback);
    }

    public void Dispose() => Disposed = true;
}
