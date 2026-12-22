using MusicApp.Core.Library;
using MusicApp.Core.Playback;
using MusicApp.Linux.Platform;
using Tmds.DBus.Protocol;

namespace MusicApp.Linux.Tests;

/// <summary>
/// The tray icon as KDE Plasma, XFCE, Cinnamon or GNOME's AppIndicator extension see it, over a private bus
/// with a stand-in StatusNotifierWatcher.
/// </summary>
public sealed class StatusNotifierTrayTests : IDisposable
{
    private const string ItemIface = "org.kde.StatusNotifierItem";
    private const string MenuIface = "com.canonical.dbusmenu";
    private readonly PrivateSessionBus _bus = new();
    private static readonly Song Song = new(7, "Night Drive", "The Synths", "vid7", "/music/vid7.opus", 180_000, DateTimeOffset.UnixEpoch, null);

    public void Dispose() => _bus.Dispose();

    /// <summary>What the desktop's tray runs: it owns the watcher name and records the items that register.</summary>
    private sealed class FakeWatcher : IPathMethodHandler, IDisposable
    {
        public readonly DBusConnection Connection;
        public readonly TaskCompletionSource<string> Registered = new(TaskCreationOptions.RunContinuationsAsynchronously);
        public string Path => "/StatusNotifierWatcher";
        public bool HandlesChildPaths => false;

        public FakeWatcher(string address) => Connection = new DBusConnection(address);

        public async Task StartAsync()
        {
            await Connection.ConnectAsync();
            Connection.AddMethodHandler(this);
            await Connection.RequestNameAsync("org.kde.StatusNotifierWatcher");
        }

        public ValueTask HandleMethodAsync(MethodContext context)
        {
            if (context.Request.MemberAsString == "RegisterStatusNotifierItem")
            {
                var service = context.Request.GetBodyReader().ReadString();
                // An item may pass its bus name or only its object path; the sender is the bus name then.
                Registered.TrySetResult(service.StartsWith('/') ? context.Request.SenderAsString! : service);
                using var w = context.CreateReplyWriter(null!);
                context.Reply(w.CreateMessage());
            }
            else
            {
                context.ReplyUnknownMethodError();
            }
            return ValueTask.CompletedTask;
        }

        public void Dispose() => Connection.Dispose();
    }

    private async Task<FakeWatcher> WatcherAsync()
    {
        Assert.True(_bus.Address is not null, "These tests need dbus-daemon (apt install dbus).");
        var watcher = new FakeWatcher(_bus.Address!);
        await watcher.StartAsync();
        return watcher;
    }

    private async Task<StatusNotifierTray> TrayAsync()
    {
        Assert.True(_bus.Address is not null, "These tests need dbus-daemon (apt install dbus).");
        var tray = new StatusNotifierTray(_bus.Address!, iconName: "io.github.crazyman28.MusicApp");
        await tray.Ready.WaitAsync(TimeSpan.FromSeconds(10));
        return tray;
    }

    private async Task<DBusConnection> ClientAsync()
    {
        var c = new DBusConnection(_bus.Address!);
        await c.ConnectAsync();
        return c;
    }

    private static Task<VariantValue> GetAsync(DBusConnection c, string dest, string path, string iface, string property)
    {
        using var w = c.GetMessageWriter();
        w.WriteMethodCallHeader(dest, path, "org.freedesktop.DBus.Properties", "Get", "ss", MessageFlags.None);
        w.WriteString(iface);
        w.WriteString(property);
        return c.CallMethodAsync(w.CreateMessage(), (m, _) => m.GetBodyReader().ReadVariantValue(), null);
    }

    private static Task CallAsync(DBusConnection c, string dest, string path, string iface, string member, string? signature = null, int a = 0, int b = 0)
    {
        using var w = c.GetMessageWriter();
        w.WriteMethodCallHeader(dest, path, iface, member, signature, MessageFlags.None);
        if (signature == "ii") { w.WriteInt32(a); w.WriteInt32(b); }
        return c.CallMethodAsync(w.CreateMessage());
    }

    private static Task ScrollAsync(DBusConnection c, string dest, int delta)
    {
        using var w = c.GetMessageWriter();
        w.WriteMethodCallHeader(dest, "/StatusNotifierItem", ItemIface, "Scroll", "is", MessageFlags.None);
        w.WriteInt32(delta);
        w.WriteString("vertical");
        return c.CallMethodAsync(w.CreateMessage());
    }

    private static Task ClickAsync(DBusConnection c, string dest, int id)
    {
        using var w = c.GetMessageWriter();
        w.WriteMethodCallHeader(dest, "/MenuBar", MenuIface, "Event", "isvu", MessageFlags.None);
        w.WriteInt32(id);
        w.WriteString("clicked");
        w.WriteVariantInt32(0);
        w.WriteUInt32(0);
        return c.CallMethodAsync(w.CreateMessage());
    }

    /// <summary>The menu's items (id, label) as GetLayout returns them.</summary>
    private static Task<List<(int Id, string Label, bool Enabled)>> LayoutAsync(DBusConnection c, string dest)
    {
        using var w = c.GetMessageWriter();
        w.WriteMethodCallHeader(dest, "/MenuBar", MenuIface, "GetLayout", "iias", MessageFlags.None);
        w.WriteInt32(0);
        w.WriteInt32(-1);
        w.WriteArray(Array.Empty<string>());
        return c.CallMethodAsync(w.CreateMessage(), (m, _) =>
        {
            var r = m.GetBodyReader();
            r.ReadUInt32(); // revision
            r.AlignStruct();
            r.ReadInt32();
            r.ReadDictionaryOfStringToVariantValue();
            var items = new List<(int, string, bool)>();
            foreach (var child in r.ReadArrayOfVariantValue())
            {
                var item = child.Type == VariantValueType.Variant ? child.GetVariantValue() : child;
                var props = item.GetItem(1).GetDictionary<string, VariantValue>();
                var label = props.TryGetValue("label", out var l) ? l.GetString() : "";
                var enabled = !props.TryGetValue("enabled", out var e) || e.GetBool();
                items.Add((item.GetItem(0).GetInt32(), label, enabled));
            }
            return items;
        }, null);
    }

    [Fact]
    public async Task Without_a_tray_on_the_desktop_it_is_not_available()
    {
        using var tray = await TrayAsync();
        Assert.False(tray.Available);
    }

    [Fact]
    public async Task Registers_with_the_desktops_tray()
    {
        using var watcher = await WatcherAsync();
        using var tray = await TrayAsync();

        var service = await watcher.Registered.Task.WaitAsync(TimeSpan.FromSeconds(10));
        Assert.Equal(tray.BusName, service);
        Assert.True(tray.Available);
    }

    [Fact]
    public async Task Registers_when_a_tray_appears_later()
    {
        using var tray = await TrayAsync();
        var available = new TaskCompletionSource();
        tray.AvailabilityChanged += (_, _) => { if (tray.Available) available.TrySetResult(); };

        using var watcher = await WatcherAsync();

        await watcher.Registered.Task.WaitAsync(TimeSpan.FromSeconds(10));
        await available.Task.WaitAsync(TimeSpan.FromSeconds(10));
    }

    [Fact]
    public async Task Describes_itself_like_an_app_icon_with_a_menu()
    {
        using var watcher = await WatcherAsync();
        using var tray = await TrayAsync();
        using var c = await ClientAsync();
        var name = tray.BusName!;

        Assert.Equal("io.github.crazyman28.MusicApp", (await GetAsync(c, name, "/StatusNotifierItem", ItemIface, "IconName")).GetString());
        Assert.Equal("MusicApp", (await GetAsync(c, name, "/StatusNotifierItem", ItemIface, "Title")).GetString());
        Assert.Equal("ApplicationStatus", (await GetAsync(c, name, "/StatusNotifierItem", ItemIface, "Category")).GetString());
        Assert.Equal("Active", (await GetAsync(c, name, "/StatusNotifierItem", ItemIface, "Status")).GetString());
        Assert.Equal("/MenuBar", (await GetAsync(c, name, "/StatusNotifierItem", ItemIface, "Menu")).GetObjectPathAsString());
        Assert.False((await GetAsync(c, name, "/StatusNotifierItem", ItemIface, "ItemIsMenu")).GetBool());
    }

    [Fact]
    public async Task The_menu_follows_the_player_and_runs_commands()
    {
        using var watcher = await WatcherAsync();
        using var tray = await TrayAsync();
        using var c = await ClientAsync();
        var name = tray.BusName!;
        var commands = new List<TrayCommand>();
        tray.CommandRequested += (_, cmd) => { lock (commands) commands.Add(cmd); };

        var items = await LayoutAsync(c, name);
        Assert.Equal(["Play", "Next", "Previous", "", "Mini player", "Show MusicApp", "", "Quit"], items.Select(i => i.Label));
        Assert.False(items[0].Enabled);

        tray.Update(new NowPlaying(Song, true, TimeSpan.Zero, TimeSpan.FromSeconds(180)));
        items = await LayoutAsync(c, name);
        Assert.Equal("Pause", items[0].Label);
        Assert.True(items[0].Enabled);

        await ClickAsync(c, name, items.Single(i => i.Label == "Next").Id);
        await ClickAsync(c, name, items.Single(i => i.Label == "Quit").Id);
        lock (commands) Assert.Equal([TrayCommand.Next, TrayCommand.Quit], commands);
    }

    [Fact]
    public async Task Clicking_the_icon_shows_the_window_and_middle_click_plays_or_pauses()
    {
        using var watcher = await WatcherAsync();
        using var tray = await TrayAsync();
        using var c = await ClientAsync();
        var commands = new List<TrayCommand>();
        tray.CommandRequested += (_, cmd) => { lock (commands) commands.Add(cmd); };

        await CallAsync(c, tray.BusName!, "/StatusNotifierItem", ItemIface, "Activate", "ii", 10, 10);
        await CallAsync(c, tray.BusName!, "/StatusNotifierItem", ItemIface, "SecondaryActivate", "ii", 10, 10);

        lock (commands) Assert.Equal([TrayCommand.Show, TrayCommand.PlayPause], commands);
    }

    [Fact]
    public async Task Scrolling_on_the_icon_changes_the_volume()
    {
        using var watcher = await WatcherAsync();
        using var tray = await TrayAsync();
        using var c = await ClientAsync();
        var scrolled = new TaskCompletionSource<int>();
        tray.VolumeScrolled += (_, steps) => scrolled.TrySetResult(steps);

        await ScrollAsync(c, tray.BusName!, 120);

        Assert.True(await scrolled.Task.WaitAsync(TimeSpan.FromSeconds(5)) > 0);
    }

    [Fact]
    public async Task The_tooltip_names_the_song()
    {
        using var watcher = await WatcherAsync();
        using var tray = await TrayAsync();
        using var c = await ClientAsync();
        tray.Update(new NowPlaying(Song, true, TimeSpan.Zero, TimeSpan.FromSeconds(180)));

        var tip = await GetAsync(c, tray.BusName!, "/StatusNotifierItem", ItemIface, "ToolTip");
        Assert.Equal("Night Drive", tip.GetItem(2).GetString());
        Assert.Equal("The Synths", tip.GetItem(3).GetString());
    }
}
