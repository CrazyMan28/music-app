using MusicApp.Core.Playback;
using MusicApp.Linux.Platform;

namespace MusicApp.Linux.Tests;

/// <summary>The stand-in handed to the engine while pactl is still being asked, so the two start side by side.</summary>
public sealed class DeferredAudioDeviceMonitorTests
{
    private sealed class FakeMonitor(AudioOutputKind kind) : IAudioDeviceMonitor
    {
        public AudioOutputKind CurrentKind { get; set; } = kind;
        public bool Disposed { get; private set; }
        public event EventHandler<AudioOutputKind>? DefaultOutputChanged;
        public event EventHandler<AudioOutputKind>? OutputRemoved;
        public void Change(AudioOutputKind k) { CurrentKind = k; DefaultOutputChanged?.Invoke(this, k); }
        public void Remove(AudioOutputKind k) => OutputRemoved?.Invoke(this, k);
        public void Dispose() => Disposed = true;
    }

    [Fact]
    public void Before_the_real_monitor_the_output_is_unknown_and_nothing_happens()
    {
        using var deferred = new DeferredAudioDeviceMonitor();
        Assert.Equal(AudioOutputKind.Unknown, deferred.CurrentKind);
    }

    [Fact]
    public void Attaching_reports_the_output_then_forwards_its_events()
    {
        using var deferred = new DeferredAudioDeviceMonitor();
        var seen = new List<string>();
        deferred.DefaultOutputChanged += (_, k) => seen.Add($"changed {k}");
        deferred.OutputRemoved += (_, k) => seen.Add($"removed {k}");
        var real = new FakeMonitor(AudioOutputKind.Headphones);

        deferred.Attach(real);
        real.Remove(AudioOutputKind.Headphones);
        real.Change(AudioOutputKind.Speakers);

        Assert.Equal(["changed Headphones", "removed Headphones", "changed Speakers"], seen);
        Assert.Equal(AudioOutputKind.Speakers, deferred.CurrentKind);
    }

    [Fact]
    public void Attaching_nothing_keeps_it_quiet()
    {
        using var deferred = new DeferredAudioDeviceMonitor();
        var fired = false;
        deferred.DefaultOutputChanged += (_, _) => fired = true;
        deferred.Attach(null);
        Assert.False(fired);
        Assert.Equal(AudioOutputKind.Unknown, deferred.CurrentKind);
    }

    [Fact]
    public void Disposing_disposes_the_real_one_even_when_it_comes_later()
    {
        var deferred = new DeferredAudioDeviceMonitor();
        var early = new FakeMonitor(AudioOutputKind.Speakers);
        deferred.Attach(early);
        deferred.Dispose();
        Assert.True(early.Disposed);

        var late = new DeferredAudioDeviceMonitor();
        late.Dispose();
        var real = new FakeMonitor(AudioOutputKind.Speakers);
        late.Attach(real);
        Assert.True(real.Disposed);
    }
}
