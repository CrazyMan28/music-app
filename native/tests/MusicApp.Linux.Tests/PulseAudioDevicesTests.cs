using MusicApp.Core.Playback;
using MusicApp.Linux.Platform;

namespace MusicApp.Linux.Tests;

/// <summary>The pure half of the PulseAudio/PipeWire monitor: reading <c>pactl -f json</c> and telling what changed.</summary>
public sealed class PulseAudioDevicesTests
{
    private const string Sinks = """
        [
          {"index":0,"name":"alsa_output.pci-0000_00_1f.3.analog-stereo","description":"Built-in Audio",
           "properties":{"device.bus":"pci","device.form_factor":"internal","device.api":"alsa"},
           "ports":[{"name":"analog-output-speaker","description":"Speakers","type":"Speaker","availability":"unknown"},
                    {"name":"analog-output-headphones","description":"Headphones","type":"Headphones","availability":"available"}],
           "active_port":"analog-output-headphones"},
          {"index":1,"name":"bluez_output.AA_BB_CC_DD_EE_FF.1","description":"WH-1000XM4",
           "properties":{"device.bus":"bluetooth","device.api":"bluez5","device.form_factor":"headset"},
           "ports":[],"active_port":null},
          {"index":2,"name":"alsa_output.pci-0000_01_00.1.hdmi-stereo","description":"HDMI",
           "properties":{"device.bus":"pci"},
           "ports":[{"name":"hdmi-output-0","description":"HDMI / DisplayPort","availability":"available"}],
           "active_port":"hdmi-output-0"}
        ]
        """;

    [Fact]
    public void Reads_the_sinks_pactl_lists()
    {
        var sinks = PulseAudioDevices.ParseSinks(Sinks)!;
        Assert.Equal(3, sinks.Count);
        Assert.Equal("analog-output-headphones", sinks[0].ActivePort);
        Assert.Equal("Headphones", sinks[0].ActivePortType);
        Assert.Equal("bluetooth", sinks[1].Properties["device.bus"]);
        Assert.Null(sinks[1].ActivePort);
    }

    [Fact]
    public void Kind_comes_from_bus_then_port_then_form_factor()
    {
        var sinks = PulseAudioDevices.ParseSinks(Sinks)!;
        Assert.Equal(AudioOutputKind.Headphones, PulseAudioDevices.KindOf(sinks[0]));
        Assert.Equal(AudioOutputKind.Bluetooth, PulseAudioDevices.KindOf(sinks[1]));
        Assert.Equal(AudioOutputKind.Other, PulseAudioDevices.KindOf(sinks[2]));
    }

    [Theory]
    [InlineData("analog-output-speaker", null, null, AudioOutputKind.Speakers)]
    [InlineData("analog-output-headphones", null, null, AudioOutputKind.Headphones)]
    [InlineData("[Out] Headset", null, null, AudioOutputKind.Headphones)]
    [InlineData("iec958-stereo-output", null, null, AudioOutputKind.Other)]
    [InlineData(null, "Speaker", null, AudioOutputKind.Speakers)]
    [InlineData(null, null, "headphone", AudioOutputKind.Headphones)]
    [InlineData(null, null, "speaker", AudioOutputKind.Speakers)]
    [InlineData(null, null, "internal", AudioOutputKind.Speakers)]
    [InlineData(null, null, null, AudioOutputKind.Unknown)]
    public void Kind_of_a_wired_output(string? port, string? portType, string? formFactor, AudioOutputKind expected)
    {
        var props = new Dictionary<string, string>();
        if (formFactor is not null) props["device.form_factor"] = formFactor;
        Assert.Equal(expected, PulseAudioDevices.KindOf(new PulseSink("alsa_output.x", "X", port, portType, props)));
    }

    [Fact]
    public void A_bluez_sink_is_bluetooth_even_without_properties() =>
        Assert.Equal(AudioOutputKind.Bluetooth, PulseAudioDevices.KindOf(new PulseSink("bluez_output.11_22.1", null, null, null, new Dictionary<string, string>())));

    [Fact]
    public void Bad_json_is_not_a_list_of_sinks()
    {
        Assert.Null(PulseAudioDevices.ParseSinks("Connection failure: Connection refused"));
        Assert.Null(PulseAudioDevices.ParseSinks("{\"not\":\"a list\"}"));
        Assert.NotNull(PulseAudioDevices.ParseSinks("[]"));
    }

    [Fact]
    public void Bad_json_is_not_server_info()
    {
        Assert.False(PulseAudioDevices.TryParseDefaultSink("garbage", out _));
        Assert.True(PulseAudioDevices.TryParseDefaultSink("""{"server_name":"pulseaudio"}""", out var none));
        Assert.Null(none);
    }

    [Fact]
    public void Reads_the_default_sink_from_pactl_info() =>
        Assert.Equal("hp", PulseAudioDevices.ParseDefaultSink("""{"server_name":"pulseaudio","default_sink_name":"hp"}"""));

    private static PulseSink Sink(string name, string formFactor) =>
        new(name, name, null, null, new Dictionary<string, string> { ["device.form_factor"] = formFactor });

    private static readonly PulseSink Hp = Sink("hp", "headphone"), Spk = Sink("spk", "speaker");

    [Fact]
    public void Switching_the_default_output_is_reported_with_the_new_kind()
    {
        var before = new AudioSnapshot("hp", [Hp, Spk]);
        var after = new AudioSnapshot("spk", [Hp, Spk]);
        Assert.Equal([new AudioDeviceChange(AudioDeviceChangeKind.DefaultChanged, AudioOutputKind.Speakers)], AudioSnapshot.Changes(before, after));
    }

    [Fact]
    public void Unplugging_the_output_in_use_is_a_removal_then_the_new_default()
    {
        var before = new AudioSnapshot("hp", [Hp, Spk]);
        var after = new AudioSnapshot("spk", [Spk]);
        Assert.Equal(
            [new AudioDeviceChange(AudioDeviceChangeKind.Removed, AudioOutputKind.Headphones), new AudioDeviceChange(AudioDeviceChangeKind.DefaultChanged, AudioOutputKind.Speakers)],
            AudioSnapshot.Changes(before, after));
    }

    [Fact]
    public void The_same_sink_switching_from_headphones_to_speakers_is_a_change()
    {
        // A laptop's headphone jack: one sink, the active port moves when the plug comes out.
        var headphones = new PulseSink("alsa", "Built-in", "analog-output-headphones", "Headphones", new Dictionary<string, string>());
        var speakers = headphones with { ActivePort = "analog-output-speaker", ActivePortType = "Speaker" };
        Assert.Equal([new AudioDeviceChange(AudioDeviceChangeKind.DefaultChanged, AudioOutputKind.Speakers)],
            AudioSnapshot.Changes(new AudioSnapshot("alsa", [headphones]), new AudioSnapshot("alsa", [speakers])));
    }

    [Fact]
    public void Other_outputs_coming_and_going_change_nothing()
    {
        var before = new AudioSnapshot("spk", [Spk]);
        Assert.Empty(AudioSnapshot.Changes(before, new AudioSnapshot("spk", [Spk, Hp])));
        Assert.Empty(AudioSnapshot.Changes(new AudioSnapshot("spk", [Spk, Hp]), before));
    }

    [Fact]
    public void Kind_of_the_snapshot_is_its_default_sinks()
    {
        Assert.Equal(AudioOutputKind.Headphones, new AudioSnapshot("hp", [Hp, Spk]).CurrentKind);
        Assert.Equal(AudioOutputKind.Unknown, new AudioSnapshot(null, []).CurrentKind);
    }
}
