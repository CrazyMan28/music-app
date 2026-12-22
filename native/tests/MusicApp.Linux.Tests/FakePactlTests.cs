using MusicApp.Core.Playback;
using MusicApp.Linux.Platform;

namespace MusicApp.Linux.Tests;

/// <summary>The monitor against a scripted pactl: what it does when pactl answers nonsense, nothing for a moment, or is too old.</summary>
public sealed class FakePactlTests : IDisposable
{
    private const string Headphones = """[{"name":"hp","description":"Headphones","active_port":"analog-output-headphones","ports":[{"name":"analog-output-headphones","type":"Headphones"}],"properties":{}}]""";
    private readonly string _dir = Directory.CreateTempSubdirectory("musicapp-pactl-").FullName;

    public FakePactlTests() => File.WriteAllText(Path.Combine(_dir, "sinks"), Headphones);

    public void Dispose() => Directory.Delete(_dir, recursive: true);

    /// <summary>
    /// A pactl that answers <c>info</c> with the default sink "hp", <c>list sinks</c> with the file "sinks" (or,
    /// once, with "next" when it exists), and <c>subscribe</c> with a sink event each time the file "event" appears.
    /// With <paramref name="old"/> it is a pactl before 16: no <c>-f json</c>.
    /// </summary>
    private string Pactl(bool old = false)
    {
        var path = Path.Combine(_dir, "pactl");
        var json = old
            ? """
              [ "$1" = "-f" ] && { echo "pactl: unrecognized option '-f'" >&2; exit 1; }
              [ "$1" = "info" ] && { echo "Server Name: pulseaudio"; echo "Default Sink: hp"; exit 0; }
              """
            : "";
        File.WriteAllText(path, $$"""
            #!/bin/sh
            d='{{_dir}}'
            {{json}}
            case "$*" in
              "-f json info") echo '{"server_name":"pulseaudio","default_sink_name":"hp"}' ;;
              "-f json list sinks") if [ -f "$d/next" ]; then cat "$d/next"; rm -f "$d/next"; else cat "$d/sinks"; fi ;;
              subscribe) while true; do if [ -f "$d/event" ]; then rm -f "$d/event"; echo "Event 'change' on sink #1"; fi; sleep 0.05; done ;;
              *) exit 1 ;;
            esac
            """.Replace("\r", ""));
        if (!OperatingSystem.IsWindows()) File.SetUnixFileMode(path, UnixFileMode.UserRead | UnixFileMode.UserWrite | UnixFileMode.UserExecute);
        return path;
    }

    private void Event() => File.WriteAllText(Path.Combine(_dir, "event"), "");

    private static async Task<bool> Fires(PulseAudioDeviceMonitor monitor, Action act)
    {
        var fired = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        monitor.OutputRemoved += (_, _) => fired.TrySetResult();
        monitor.DefaultOutputChanged += (_, _) => fired.TrySetResult();
        act();
        return await Task.WhenAny(fired.Task, Task.Delay(2500)) == fired.Task;
    }

    [Fact]
    public async Task The_fake_reports_a_real_unplug()
    {
        using var monitor = PulseAudioDeviceMonitor.TryStart(Pactl())!;
        Assert.Equal(AudioOutputKind.Headphones, monitor.CurrentKind);
        Assert.True(await Fires(monitor, () =>
        {
            File.WriteAllText(Path.Combine(_dir, "sinks"), """[{"name":"spk","active_port":"speaker","ports":[{"name":"speaker","type":"Speaker"}],"properties":{}}]""");
            Event();
        }));
    }

    [Fact]
    public async Task Garbage_from_pactl_is_not_an_unplug()
    {
        using var monitor = PulseAudioDeviceMonitor.TryStart(Pactl())!;
        Assert.False(await Fires(monitor, () =>
        {
            File.WriteAllText(Path.Combine(_dir, "next"), "Connection failure: Connection refused");
            Event();
        }));
        Assert.Equal(AudioOutputKind.Headphones, monitor.CurrentKind);
    }

    [Fact]
    public async Task No_sinks_for_a_moment_is_not_an_unplug()
    {
        using var monitor = PulseAudioDeviceMonitor.TryStart(Pactl())!;
        Assert.False(await Fires(monitor, () =>
        {
            File.WriteAllText(Path.Combine(_dir, "next"), "[]");
            Event();
        }));
        Assert.Equal(AudioOutputKind.Headphones, monitor.CurrentKind);
    }

    [Fact]
    public async Task No_sinks_that_stay_gone_is_an_unplug()
    {
        using var monitor = PulseAudioDeviceMonitor.TryStart(Pactl())!;
        Assert.True(await Fires(monitor, () =>
        {
            File.WriteAllText(Path.Combine(_dir, "sinks"), "[]");
            Event();
        }));
    }

    [Fact]
    public void A_pactl_too_old_for_json_says_so()
    {
        var pactl = Pactl(old: true);
        Assert.Null(PulseAudioDeviceMonitor.TryStart(pactl));
        Assert.Contains("too old", PulseAudioDeviceMonitor.WhyUnavailable(pactl));
    }

    [Fact]
    public void No_pactl_says_so() =>
        Assert.Contains("pactl", PulseAudioDeviceMonitor.WhyUnavailable("/nonexistent/pactl"));
}
