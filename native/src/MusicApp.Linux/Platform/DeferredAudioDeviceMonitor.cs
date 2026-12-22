using MusicApp.Core.Playback;

namespace MusicApp.Linux.Platform;

/// <summary>
/// Handed to the engine while pactl is still being asked, so the two start side by side. Until
/// <see cref="Attach"/> the output is <see cref="AudioOutputKind.Unknown"/>; attaching reports the real output
/// as a change (Unknown to anything pauses nothing) and forwards the real monitor's events from then on.
/// Disposing disposes the real monitor, also one attached afterwards.
/// </summary>
public sealed class DeferredAudioDeviceMonitor : IAudioDeviceMonitor
{
    private readonly Lock _gate = new();
    private IAudioDeviceMonitor? _real;
    private bool _disposed;

    public AudioOutputKind CurrentKind
    {
        get
        {
            lock (_gate) return _real?.CurrentKind ?? AudioOutputKind.Unknown;
        }
    }

    public event EventHandler<AudioOutputKind>? DefaultOutputChanged;
    public event EventHandler<AudioOutputKind>? OutputRemoved;

    /// <summary>The real monitor, or null when there is none (no pactl or sound server).</summary>
    public void Attach(IAudioDeviceMonitor? monitor)
    {
        if (monitor is null) return;
        lock (_gate)
        {
            if (_disposed)
            {
                monitor.Dispose();
                return;
            }
            _real = monitor;
        }
        monitor.DefaultOutputChanged += (_, kind) => DefaultOutputChanged?.Invoke(this, kind);
        monitor.OutputRemoved += (_, kind) => OutputRemoved?.Invoke(this, kind);
        DefaultOutputChanged?.Invoke(this, monitor.CurrentKind);
    }

    public void Dispose()
    {
        IAudioDeviceMonitor? real;
        lock (_gate)
        {
            if (_disposed) return;
            _disposed = true;
            real = _real;
        }
        real?.Dispose();
    }
}
