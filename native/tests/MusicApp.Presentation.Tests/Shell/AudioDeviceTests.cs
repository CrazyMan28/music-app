using MusicApp.Core.Playback;
using MusicApp.Presentation.Shell;

namespace MusicApp.Presentation.Tests.Shell;

public class AudioOutputKindsTests
{
    // EndpointFormFactor: RemoteNetworkDevice 0, Speakers 1, LineLevel 2, Headphones 3, Microphone 4, Headset 5,
    // Handset 6, UnknownDigitalPassthrough 7, SPDIF 8, DigitalAudioDisplayDevice 9, UnknownFormFactor 10.
    [Theory]
    [InlineData(1, AudioOutputKind.Speakers)]
    [InlineData(3, AudioOutputKind.Headphones)]
    [InlineData(5, AudioOutputKind.Headphones)]
    [InlineData(6, AudioOutputKind.Headphones)]
    [InlineData(9, AudioOutputKind.Other)] // HDMI / DisplayPort monitor
    [InlineData(8, AudioOutputKind.Other)]
    [InlineData(2, AudioOutputKind.Other)]
    [InlineData(0, AudioOutputKind.Other)]
    [InlineData(10, AudioOutputKind.Unknown)]
    [InlineData(42, AudioOutputKind.Unknown)]
    public void Wired_outputs_by_form_factor(int formFactor, AudioOutputKind expected) =>
        Assert.Equal(expected, AudioOutputKinds.From(new AudioEndpoint("{0.0.0.00000000}.{a}", formFactor, "HDAUDIO")));

    [Theory]
    [InlineData("BTHENUM")]
    [InlineData("bthenum")]
    [InlineData("BTHLEDevice")]
    [InlineData("BTHHFENUM")]
    public void Bluetooth_by_the_enumerator_whatever_the_form_factor(string enumerator)
    {
        Assert.Equal(AudioOutputKind.Bluetooth, AudioOutputKinds.From(new AudioEndpoint("{0.0.0.00000000}.{b}", 3, enumerator)));
        Assert.Equal(AudioOutputKind.Bluetooth, AudioOutputKinds.From(new AudioEndpoint("{0.0.0.00000000}.{b}", 1, enumerator)));
    }

    [Fact]
    public void Bluetooth_by_the_device_id()
    {
        var id = @"{0.0.0.00000000}.{c}#BTHENUM\{0000110b-0000-1000-8000-00805f9b34fb}";
        Assert.Equal(AudioOutputKind.Bluetooth, AudioOutputKinds.From(new AudioEndpoint(id, null, null)));
    }

    [Fact]
    public void Nothing_known_is_unknown()
    {
        Assert.Equal(AudioOutputKind.Unknown, AudioOutputKinds.From(null));
        Assert.Equal(AudioOutputKind.Unknown, AudioOutputKinds.From(new AudioEndpoint("x", null, null)));
        Assert.Equal(AudioOutputKind.Speakers, AudioOutputKinds.From(new AudioEndpoint("x", 1, null)));
    }
}

public class EndpointAudioDeviceMonitorTests
{
    private sealed class FakeSource : IAudioEndpointSource
    {
        public Dictionary<string, AudioEndpoint> Devices { get; } = [];
        public string? Default { get; set; }
        public bool Disposed { get; private set; }
        public event EventHandler<string?>? DefaultOutputChanged;
        public event EventHandler<string>? OutputGone;
        public string? DefaultOutputId() => Default;
        public AudioEndpoint? Describe(string id) => id == "broken" ? throw new InvalidOperationException("gone") : Devices.GetValueOrDefault(id);
        public void ChangeDefault(string? id) { Default = id; DefaultOutputChanged?.Invoke(this, id); }
        public void Gone(string id) => OutputGone?.Invoke(this, id);
        public void Dispose() => Disposed = true;
    }

    private readonly FakeSource _source = new();

    public EndpointAudioDeviceMonitorTests()
    {
        _source.Devices["phones"] = new AudioEndpoint("phones", 3, "HDAUDIO");
        _source.Devices["speakers"] = new AudioEndpoint("speakers", 1, "HDAUDIO");
        _source.Devices["buds"] = new AudioEndpoint("buds", 3, "BTHENUM");
        _source.Default = "phones";
    }

    [Fact]
    public void Knows_the_kind_of_the_output_in_use()
    {
        using var monitor = new EndpointAudioDeviceMonitor(_source);
        Assert.Equal(AudioOutputKind.Headphones, monitor.CurrentKind);
    }

    [Fact]
    public void Reports_a_new_default_output_with_its_kind()
    {
        using var monitor = new EndpointAudioDeviceMonitor(_source);
        var changes = new List<AudioOutputKind>();
        monitor.DefaultOutputChanged += (_, k) => changes.Add(k);

        _source.ChangeDefault("speakers");
        _source.ChangeDefault("speakers"); // Windows tells each role (console, multimedia) separately
        _source.ChangeDefault("buds");

        Assert.Equal([AudioOutputKind.Speakers, AudioOutputKind.Bluetooth], changes);
        Assert.Equal(AudioOutputKind.Bluetooth, monitor.CurrentKind);
    }

    [Fact]
    public void No_output_left_is_unknown()
    {
        using var monitor = new EndpointAudioDeviceMonitor(_source);
        var changes = new List<AudioOutputKind>();
        monitor.DefaultOutputChanged += (_, k) => changes.Add(k);
        _source.ChangeDefault(null);
        Assert.Equal([AudioOutputKind.Unknown], changes);
    }

    [Fact]
    public void Reports_the_output_in_use_going_away_once()
    {
        using var monitor = new EndpointAudioDeviceMonitor(_source);
        var removed = new List<AudioOutputKind>();
        monitor.OutputRemoved += (_, k) => removed.Add(k);

        _source.Gone("speakers"); // not the one in use
        _source.Gone("phones");   // unplugged...
        _source.Gone("phones");   // ...then removed

        Assert.Equal([AudioOutputKind.Headphones], removed);
    }

    [Fact]
    public void A_later_output_can_go_away_too()
    {
        using var monitor = new EndpointAudioDeviceMonitor(_source);
        var removed = new List<AudioOutputKind>();
        monitor.OutputRemoved += (_, k) => removed.Add(k);

        _source.Gone("phones");
        _source.ChangeDefault("buds");
        _source.Gone("buds");

        Assert.Equal([AudioOutputKind.Headphones, AudioOutputKind.Bluetooth], removed);
    }

    [Fact]
    public void A_device_that_cannot_be_read_is_unknown()
    {
        _source.Default = "broken";
        using var monitor = new EndpointAudioDeviceMonitor(_source);
        Assert.Equal(AudioOutputKind.Unknown, monitor.CurrentKind);
    }

    [Fact]
    public void Dispose_closes_the_source_and_stops_reporting()
    {
        var monitor = new EndpointAudioDeviceMonitor(_source);
        var changes = 0;
        monitor.DefaultOutputChanged += (_, _) => changes++;
        monitor.Dispose();
        _source.ChangeDefault("speakers");
        Assert.True(_source.Disposed);
        Assert.Equal(0, changes);
    }
}
