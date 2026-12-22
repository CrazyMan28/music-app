using MusicApp.Core.Library;
using MusicApp.Core.Playback;
using MusicApp.Linux.Platform;
using Tmds.DBus.Protocol;

namespace MusicApp.Linux.Tests;

/// <summary>Drives the MPRIS service the way GNOME Shell and KDE do, over a private session bus.</summary>
public sealed class MprisMediaControlsTests : IClassFixture<PrivateSessionBus>
{
    private const string Name = "org.mpris.MediaPlayer2.musicapp";
    private const string Path = "/org/mpris/MediaPlayer2";
    private const string PlayerIface = "org.mpris.MediaPlayer2.Player";
    private readonly PrivateSessionBus _bus;

    public MprisMediaControlsTests(PrivateSessionBus bus) => _bus = bus;

    private static readonly Song Song = new(7, "Night Drive", "The Synths", "vid7", "/music/vid7.opus", 180_000, DateTimeOffset.UnixEpoch, null);

    private async Task<(MprisMediaControls Controls, DBusConnection Client)> StartAsync(Func<TimeSpan>? livePosition = null)
    {
        Assert.True(_bus.Address is not null, "These tests need dbus-daemon (apt install dbus).");
        var controls = new MprisMediaControls(_bus.Address!, livePosition);
        await controls.Ready.WaitAsync(TimeSpan.FromSeconds(10));
        var client = new DBusConnection(_bus.Address!);
        await client.ConnectAsync();
        return (controls, client);
    }

    private static Task CallAsync(DBusConnection c, string iface, string member)
    {
        using var w = c.GetMessageWriter();
        w.WriteMethodCallHeader(Name, Path, iface, member, null, MessageFlags.None);
        return c.CallMethodAsync(w.CreateMessage());
    }

    private static Task<VariantValue> GetAsync(DBusConnection c, string iface, string property)
    {
        using var w = c.GetMessageWriter();
        w.WriteMethodCallHeader(Name, Path, "org.freedesktop.DBus.Properties", "Get", "ss", MessageFlags.None);
        w.WriteString(iface);
        w.WriteString(property);
        return c.CallMethodAsync(w.CreateMessage(), (m, _) => m.GetBodyReader().ReadVariantValue(), null);
    }

    [Theory]
    [InlineData("PlayPause", MediaButton.PlayPause)]
    [InlineData("Next", MediaButton.Next)]
    [InlineData("Previous", MediaButton.Previous)]
    [InlineData("Stop", MediaButton.Stop)]
    public async Task Media_keys_become_button_presses(string member, MediaButton expected)
    {
        var (controls, client) = await StartAsync();
        using var _ = controls;
        using var __ = client;
        var pressed = new TaskCompletionSource<MediaButton>();
        controls.ButtonPressed += (_, b) => pressed.TrySetResult(b);

        await CallAsync(client, PlayerIface, member);

        Assert.Equal(expected, await pressed.Task.WaitAsync(TimeSpan.FromSeconds(5)));
    }

    [Fact]
    public async Task Shows_what_is_playing()
    {
        var (controls, client) = await StartAsync();
        using var _ = controls;
        using var __ = client;

        Assert.Equal("Stopped", (await GetAsync(client, PlayerIface, "PlaybackStatus")).GetString());
        controls.Update(new NowPlaying(Song, true, TimeSpan.FromSeconds(1), TimeSpan.FromSeconds(180)));

        Assert.Equal("Playing", (await GetAsync(client, PlayerIface, "PlaybackStatus")).GetString());
        var metadata = (await GetAsync(client, PlayerIface, "Metadata")).GetDictionary<string, VariantValue>();
        Assert.Equal("Night Drive", metadata["xesam:title"].GetString());
        Assert.Equal(["The Synths"], metadata["xesam:artist"].GetArray<string>());
        Assert.Equal(180_000_000L, metadata["mpris:length"].GetInt64());
        Assert.Equal("/io/github/crazyman28/MusicApp/track/7", metadata["mpris:trackid"].GetObjectPathAsString());
    }

    private static Task SetAsync(DBusConnection c, string iface, string property, double value)
    {
        using var w = c.GetMessageWriter();
        w.WriteMethodCallHeader(Name, Path, "org.freedesktop.DBus.Properties", "Set", "ssv", MessageFlags.None);
        w.WriteString(iface);
        w.WriteString(property);
        w.WriteVariantDouble(value);
        return c.CallMethodAsync(w.CreateMessage());
    }

    [Fact]
    public async Task Position_is_read_live_when_the_desktop_asks()
    {
        var position = TimeSpan.FromSeconds(1);
        var (controls, client) = await StartAsync(() => position);
        using var _ = controls;
        using var __ = client;
        controls.Update(new NowPlaying(Song, true, TimeSpan.FromSeconds(1), TimeSpan.FromSeconds(180)));

        position = TimeSpan.FromSeconds(42); // played on; no Update since

        Assert.Equal(42_000_000L, (await GetAsync(client, PlayerIface, "Position")).GetInt64());
    }

    [Fact]
    public async Task Volume_is_the_players_and_the_desktop_can_change_it()
    {
        var volume = 0.3;
        var (controls, client) = await StartAsync();
        using var _ = controls;
        using var __ = client;
        controls.ConnectVolume(() => volume, v => volume = v);

        Assert.Equal(0.3, (await GetAsync(client, PlayerIface, "Volume")).GetDouble(), 6);
        await SetAsync(client, PlayerIface, "Volume", 0.8);
        Assert.Equal(0.8, volume, 6);
    }

    [Fact]
    public async Task Identifies_as_MusicApp_with_its_desktop_entry()
    {
        var (controls, client) = await StartAsync();
        using var _ = controls;
        using var __ = client;

        Assert.Equal("MusicApp", (await GetAsync(client, "org.mpris.MediaPlayer2", "Identity")).GetString());
        Assert.Equal("io.github.crazyman28.MusicApp", (await GetAsync(client, "org.mpris.MediaPlayer2", "DesktopEntry")).GetString());
        Assert.True((await GetAsync(client, PlayerIface, "CanGoNext")).GetBool());
    }

    [Fact]
    public async Task Raise_asks_the_app_to_show_its_window()
    {
        var (controls, client) = await StartAsync();
        using var _ = controls;
        using var __ = client;
        var raised = new TaskCompletionSource();
        controls.RaiseRequested += (_, _) => raised.TrySetResult();

        await CallAsync(client, "org.mpris.MediaPlayer2", "Raise");

        await raised.Task.WaitAsync(TimeSpan.FromSeconds(5));
    }

    [Fact]
    public async Task Changes_are_signalled_to_the_desktop()
    {
        var (controls, client) = await StartAsync();
        using var _ = controls;
        using var __ = client;
        var changed = new TaskCompletionSource<string[]>();
        await client.AddMatchAsync(
            new MatchRule { Type = MessageType.Signal, Interface = "org.freedesktop.DBus.Properties", Member = "PropertiesChanged", Path = Path },
            (m, _) =>
            {
                var r = m.GetBodyReader();
                var iface = r.ReadString();
                var props = r.ReadDictionaryOfStringToVariantValue();
                return iface == PlayerIface ? props.Keys.ToArray() : [];
            },
            (Notification<string[]> n) => { if (n.HasValue && n.Value.Length > 0) changed.TrySetResult(n.Value); },
            emitOnCapturedContext: false, ObserverFlags.None, null);

        controls.Update(new NowPlaying(Song, false, TimeSpan.Zero, TimeSpan.Zero));

        var keys = await changed.Task.WaitAsync(TimeSpan.FromSeconds(5));
        Assert.Contains("PlaybackStatus", keys);
        Assert.Contains("Metadata", keys);
    }
}
