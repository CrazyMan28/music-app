using MusicApp.Core.Playback;
using MusicApp.Linux.Platform;

namespace MusicApp.Linux.Tests;

/// <summary>The monitor against a real PulseAudio server with null sinks standing in for headphones and speakers.</summary>
public sealed class PulseAudioDeviceMonitorTests : IDisposable
{
    private readonly PrivatePulseServer _pulse = new();

    public void Dispose() => _pulse.Dispose();

    private PulseAudioDeviceMonitor Start()
    {
        Assert.True(_pulse.Server is not null, "These tests need PulseAudio (apt install pulseaudio pulseaudio-utils).");
        var monitor = PulseAudioDeviceMonitor.TryStart(environment: _pulse.Environment);
        Assert.NotNull(monitor);
        return monitor!;
    }

    [Fact]
    public void Knows_the_kind_of_the_output_in_use()
    {
        _pulse.AddSink("hp", "headphone");
        _pulse.Pactl("set-default-sink", "hp");
        using var monitor = Start();
        Assert.Equal(AudioOutputKind.Headphones, monitor.CurrentKind);
    }

    [Fact]
    public async Task Reports_a_switch_to_the_speakers()
    {
        _pulse.AddSink("hp", "headphone");
        _pulse.AddSink("spk", "speaker");
        _pulse.Pactl("set-default-sink", "hp");
        using var monitor = Start();
        var changed = new TaskCompletionSource<AudioOutputKind>();
        monitor.DefaultOutputChanged += (_, k) => changed.TrySetResult(k);

        _pulse.Pactl("set-default-sink", "spk");

        Assert.Equal(AudioOutputKind.Speakers, await changed.Task.WaitAsync(TimeSpan.FromSeconds(10)));
        Assert.Equal(AudioOutputKind.Speakers, monitor.CurrentKind);
    }

    [Fact]
    public async Task Reports_the_headphones_going_away()
    {
        var module = _pulse.AddSink("hp", "headphone");
        _pulse.AddSink("spk", "speaker");
        _pulse.Pactl("set-default-sink", "hp");
        using var monitor = Start();
        var removed = new TaskCompletionSource<AudioOutputKind>();
        monitor.OutputRemoved += (_, k) => removed.TrySetResult(k);

        _pulse.Pactl("unload-module", module);

        Assert.Equal(AudioOutputKind.Headphones, await removed.Task.WaitAsync(TimeSpan.FromSeconds(10)));
    }

    [Fact]
    public void No_server_means_no_monitor() =>
        Assert.Null(PulseAudioDeviceMonitor.TryStart(environment: new Dictionary<string, string> { ["PULSE_SERVER"] = "unix:/nonexistent/native" }));

    [Fact]
    public void No_pactl_means_no_monitor() =>
        Assert.Null(PulseAudioDeviceMonitor.TryStart(pactl: "/nonexistent/pactl"));
}
