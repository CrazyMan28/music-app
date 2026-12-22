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
        /// <summary>A default-changed report as it arrives, possibly late: the default may have moved on since.</summary>
        public void Report(string? id) => DefaultOutputChanged?.Invoke(this, id);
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
    public void Default_changes_that_arrive_out_of_order_still_follow_the_output_in_use()
    {
        using var monitor = new EndpointAudioDeviceMonitor(_source);
        var removed = new List<AudioOutputKind>();
        monitor.OutputRemoved += (_, k) => removed.Add(k);

        // phones -> speakers -> buds, but the two reports arrive the other way round.
        _source.Default = "buds";
        _source.Report("buds");
        _source.Report("speakers");

        Assert.Equal(AudioOutputKind.Bluetooth, monitor.CurrentKind);
        _source.Gone("buds"); // unplugging what plays must still pause
        Assert.Equal([AudioOutputKind.Bluetooth], removed);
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

public class OrderedWorkQueueTests
{
    [Fact]
    public async Task Work_runs_one_at_a_time_in_the_order_it_was_posted()
    {
        var done = new List<int>();
        var running = 0;
        var overlap = false;
        var failures = new List<Exception>();
        using var queue = new OrderedWorkQueue(failures.Add);
        var last = new TaskCompletionSource();
        for (var i = 0; i < 200; i++)
        {
            var n = i;
            queue.Post(() =>
            {
                if (Interlocked.Increment(ref running) > 1) overlap = true;
                if (n % 7 == 0) Thread.Sleep(1);
                lock (done) done.Add(n);
                Interlocked.Decrement(ref running);
                if (n == 199) last.TrySetResult();
            });
        }
        await last.Task.WaitAsync(TimeSpan.FromSeconds(10));
        Assert.False(overlap);
        Assert.Equal(Enumerable.Range(0, 200), done);
        Assert.Empty(failures);
    }

    [Fact]
    public async Task A_failing_item_is_reported_and_the_rest_still_run()
    {
        var failures = new List<Exception>();
        using var queue = new OrderedWorkQueue(e => { lock (failures) failures.Add(e); });
        var after = new TaskCompletionSource();
        queue.Post(() => throw new InvalidOperationException("boom"));
        queue.Post(after.SetResult);
        await after.Task.WaitAsync(TimeSpan.FromSeconds(10));
        Assert.Equal("boom", Assert.Single(failures).Message);
    }

    [Fact]
    public async Task Nothing_runs_after_dispose()
    {
        var ran = false;
        var queue = new OrderedWorkQueue(_ => { });
        queue.Dispose();
        queue.Post(() => ran = true);
        await Task.Delay(100);
        Assert.False(ran);
    }
}
