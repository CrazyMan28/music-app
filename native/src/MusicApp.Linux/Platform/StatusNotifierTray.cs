using System.Text;
using MusicApp.Core.Playback;
using Tmds.DBus.Protocol;

namespace MusicApp.Linux.Platform;

/// <summary>
/// A tray icon through the freedesktop StatusNotifierItem protocol (<c>org.kde.StatusNotifierItem</c>) with a
/// <c>com.canonical.dbusmenu</c> menu: shown by KDE Plasma, XFCE, Cinnamon, MATE, Budgie and GNOME with the
/// AppIndicator extension. GNOME has no tray of its own: when no <c>org.kde.StatusNotifierWatcher</c> is on
/// the bus, <see cref="Available"/> is false (and turns true if a tray appears later). Left click shows the
/// window, middle click plays or pauses, scrolling changes the volume. Never throws into the caller.
/// </summary>
public sealed class StatusNotifierTray : IDisposable
{
    public const string ItemPath = "/StatusNotifierItem";
    public const string MenuPath = "/MenuBar";
    private const string WatcherName = "org.kde.StatusNotifierWatcher";
    private const string ItemIface = "org.kde.StatusNotifierItem";
    private const string MenuIface = "com.canonical.dbusmenu";
    private const string PropertiesIface = "org.freedesktop.DBus.Properties";

    private readonly object _gate = new();
    private readonly string _iconName;
    private readonly string? _iconThemePath;
    private DBusConnection? _connection;
    private IDisposable? _watch;
    private NowPlaying? _now;
    private uint _revision = 1;
    private bool _available;
    private bool _disposed;

    /// <param name="busAddress">The bus to use; the user's session bus by default.</param>
    /// <param name="iconName">The icon from the icon theme.</param>
    /// <param name="iconThemePath">A folder with extra icons (the portable app's bundled ones).</param>
    public StatusNotifierTray(string? busAddress = null, string iconName = "io.github.crazyman28.MusicApp", string? iconThemePath = null)
    {
        _iconName = iconName;
        _iconThemePath = iconThemePath;
        Ready = StartAsync(busAddress ?? DBusAddress.Session);
    }

    /// <summary>Completes once the icon is on the bus (whether or not a tray shows it); faults without a session bus.</summary>
    public Task Ready { get; }

    /// <summary>A tray on the desktop shows the icon.</summary>
    public bool Available { get { lock (_gate) return _available; } }

    /// <summary>The bus name the item owns.</summary>
    public string? BusName { get; private set; }

    /// <summary><see cref="Available"/> changed (any thread).</summary>
    public event EventHandler? AvailabilityChanged;

    /// <summary>A menu item or click on the icon (any thread).</summary>
    public event EventHandler<TrayCommand>? CommandRequested;

    /// <summary>Scrolled on the icon: positive is up (louder), in wheel notches.</summary>
    public event EventHandler<int>? VolumeScrolled;

    private async Task StartAsync(string? address)
    {
        if (string.IsNullOrEmpty(address)) throw new InvalidOperationException("No D-Bus session bus (DBUS_SESSION_BUS_ADDRESS is not set).");
        var connection = new DBusConnection(address);
        await connection.ConnectAsync().ConfigureAwait(false);
        connection.AddMethodHandler(new Handler(this, ItemPath));
        connection.AddMethodHandler(new Handler(this, MenuPath));
        var name = $"org.kde.StatusNotifierItem-{Environment.ProcessId}-1";
        await connection.RequestNameAsync(name, RequestNameOptions.None).ConfigureAwait(false);
        BusName = name;
        var watch = await connection.AddMatchAsync(
            new MatchRule
            {
                Type = MessageType.Signal, Sender = "org.freedesktop.DBus", Interface = "org.freedesktop.DBus",
                Member = "NameOwnerChanged", Arg0 = WatcherName,
            },
            (m, _) =>
            {
                var r = m.GetBodyReader();
                r.ReadString();
                r.ReadString();
                return r.ReadString();
            },
            (Notification<string> n) =>
            {
                if (n.HasValue) _ = OnWatcherChangedAsync(!string.IsNullOrEmpty(n.Value));
            },
            emitOnCapturedContext: false, ObserverFlags.None, null).ConfigureAwait(false);
        lock (_gate)
        {
            if (_disposed)
            {
                watch.Dispose();
                connection.Dispose();
                return;
            }
            _connection = connection;
            _watch = watch;
        }
        await OnWatcherChangedAsync(await HasWatcherAsync(connection).ConfigureAwait(false)).ConfigureAwait(false);
    }

    private static Task<bool> HasWatcherAsync(DBusConnection connection)
    {
        using var w = connection.GetMessageWriter();
        w.WriteMethodCallHeader("org.freedesktop.DBus", "/org/freedesktop/DBus", "org.freedesktop.DBus", "NameHasOwner", "s", MessageFlags.None);
        w.WriteString(WatcherName);
        return connection.CallMethodAsync(w.CreateMessage(), (m, _) => m.GetBodyReader().ReadBool(), null);
    }

    /// <summary>The desktop's tray came or went: register with it, or note that nothing shows the icon.</summary>
    private async Task OnWatcherChangedAsync(bool present)
    {
        DBusConnection? connection;
        lock (_gate) connection = _connection;
        var registered = false;
        if (present && connection is not null)
        {
            try
            {
                await RegisterAsync(connection, BusName!).ConfigureAwait(false);
                registered = true;
            }
            catch (DBusErrorReplyException e)
            {
                App.AppLog.Warn($"The tray did not take the icon: {e.Message}");
            }
        }
        bool changed;
        lock (_gate)
        {
            changed = _available != registered;
            _available = registered;
        }
        if (changed) AvailabilityChanged?.Invoke(this, EventArgs.Empty);
    }

    private static Task RegisterAsync(DBusConnection connection, string name)
    {
        using var w = connection.GetMessageWriter();
        w.WriteMethodCallHeader(WatcherName, "/StatusNotifierWatcher", WatcherName, "RegisterStatusNotifierItem", "s", MessageFlags.None);
        w.WriteString(name);
        return connection.CallMethodAsync(w.CreateMessage());
    }

    /// <summary>Shows what plays in the tooltip and the menu (Play or Pause).</summary>
    public void Update(NowPlaying? now)
    {
        bool menuChanged, tipChanged;
        uint revision;
        lock (_gate)
        {
            var before = _now;
            _now = now;
            menuChanged = !TrayMenu.Items(before).SequenceEqual(TrayMenu.Items(now));
            tipChanged = TrayMenu.ToolTip(before) != TrayMenu.ToolTip(now);
            if (menuChanged) _revision++;
            revision = _revision;
        }
        if (menuChanged)
        {
            Emit(MenuPath, MenuIface, "LayoutUpdated", "ui", (ref MessageWriter w) =>
            {
                w.WriteUInt32(revision);
                w.WriteInt32(0);
            });
        }
        if (tipChanged) Emit(ItemPath, ItemIface, "NewToolTip", null, null);
    }

    private delegate void BodyWriter(ref MessageWriter w);

    private void Emit(string path, string iface, string member, string? signature, BodyWriter? body)
    {
        DBusConnection? connection;
        lock (_gate) connection = _connection;
        if (connection is null) return;
        var w = connection.GetMessageWriter();
        try
        {
            w.WriteSignalHeader(null, path, iface, member, signature);
            body?.Invoke(ref w);
            connection.TrySendMessage(w.CreateMessage());
        }
        finally
        {
            w.Dispose();
        }
    }

    private sealed class Handler(StatusNotifierTray tray, string path) : IPathMethodHandler
    {
        public string Path => path;
        public bool HandlesChildPaths => false;
        public ValueTask HandleMethodAsync(MethodContext context)
        {
            try
            {
                tray.Handle(context, path);
            }
            catch (Exception e)
            {
                App.AppLog.Error($"Tray: error handling {context.Request.MemberAsString}", e);
                if (!context.NoReplyExpected) context.ReplyError("org.freedesktop.DBus.Error.Failed", e.Message);
            }
            return ValueTask.CompletedTask;
        }
    }

    private void Handle(MethodContext context, string path)
    {
        var request = context.Request;
        var member = request.MemberAsString;
        if (context.IsDBusIntrospectRequest)
        {
            context.ReplyIntrospectXml([IntrospectionXml.DBusProperties, IntrospectionXml.DBusIntrospectable, path == ItemPath ? ItemXml : MenuXml], Array.Empty<string>());
            return;
        }
        if (request.InterfaceAsString == PropertiesIface)
        {
            HandleProperties(context, path, member);
            return;
        }
        if (path == ItemPath)
        {
            switch (member)
            {
                case "Activate": Raise(TrayCommand.Show); break;
                case "SecondaryActivate": Raise(TrayCommand.PlayPause); break;
                case "ContextMenu": break; // the host shows the dbusmenu itself
                case "Scroll":
                {
                    var r = request.GetBodyReader();
                    var delta = r.ReadInt32();
                    var orientation = r.ReadString();
                    if (orientation.Equals("vertical", StringComparison.OrdinalIgnoreCase) && delta != 0)
                        VolumeScrolled?.Invoke(this, delta > 0 ? Math.Max(1, delta / 120) : Math.Min(-1, delta / 120));
                    break;
                }
                default:
                    context.ReplyUnknownMethodError();
                    return;
            }
            ReplyEmpty(context);
            return;
        }
        switch (member)
        {
            case "GetLayout": ReplyLayout(context); return;
            case "GetGroupProperties": ReplyGroupProperties(context); return;
            case "GetProperty":
            {
                var r = request.GetBodyReader();
                var id = r.ReadInt32();
                var name = r.ReadString();
                var item = CurrentItems().FirstOrDefault(i => i.Id == id);
                if (item is null || !ItemProperties(item).TryGetValue(name, out var value))
                {
                    context.ReplyError("org.freedesktop.DBus.Error.InvalidArgs", $"No property {name} on item {id}");
                    return;
                }
                using var w = context.CreateReplyWriter("v");
                w.WriteVariant(value);
                context.Reply(w.CreateMessage());
                return;
            }
            case "Event":
            {
                var r = request.GetBodyReader();
                var id = r.ReadInt32();
                var eventId = r.ReadString();
                if (eventId == "clicked" && CurrentItems().FirstOrDefault(i => i.Id == id) is { Enabled: true, IsSeparator: false } item)
                    Raise(item.Command);
                ReplyEmpty(context);
                return;
            }
            case "EventGroup":
            {
                var r = request.GetBodyReader();
                var end = r.ReadArrayStart(DBusType.Struct);
                var clicked = new List<int>();
                while (r.HasNext(end))
                {
                    r.AlignStruct();
                    var id = r.ReadInt32();
                    var eventId = r.ReadString();
                    r.ReadVariantValue();
                    r.ReadUInt32();
                    if (eventId == "clicked") clicked.Add(id);
                }
                foreach (var id in clicked)
                    if (CurrentItems().FirstOrDefault(i => i.Id == id) is { Enabled: true, IsSeparator: false } item) Raise(item.Command);
                using var w = context.CreateReplyWriter("ai");
                w.WriteArray(Array.Empty<int>());
                context.Reply(w.CreateMessage());
                return;
            }
            case "AboutToShow":
            {
                using var w = context.CreateReplyWriter("b");
                w.WriteBool(false);
                context.Reply(w.CreateMessage());
                return;
            }
            case "AboutToShowGroup":
            {
                using var w = context.CreateReplyWriter("aiai");
                w.WriteArray(Array.Empty<int>());
                w.WriteArray(Array.Empty<int>());
                context.Reply(w.CreateMessage());
                return;
            }
            default:
                context.ReplyUnknownMethodError();
                return;
        }
    }

    private void Raise(TrayCommand command)
    {
        if (command != TrayCommand.None) CommandRequested?.Invoke(this, command);
    }

    private IReadOnlyList<TrayMenuItem> CurrentItems()
    {
        lock (_gate) return TrayMenu.Items(_now);
    }

    private static Dictionary<string, VariantValue> ItemProperties(TrayMenuItem item)
    {
        if (item.IsSeparator) return new() { ["type"] = VariantValue.String("separator") };
        var props = new Dictionary<string, VariantValue> { ["label"] = VariantValue.String(item.Label) };
        if (!item.Enabled) props["enabled"] = VariantValue.Bool(false);
        var icon = item.Command switch
        {
            TrayCommand.PlayPause => item.Label == "Pause" ? "media-playback-pause-symbolic" : "media-playback-start-symbolic",
            TrayCommand.Next => "media-skip-forward-symbolic",
            TrayCommand.Previous => "media-skip-backward-symbolic",
            TrayCommand.Quit => "application-exit-symbolic",
            _ => null,
        };
        if (icon is not null) props["icon-name"] = VariantValue.String(icon);
        return props;
    }

    private void ReplyLayout(MethodContext context)
    {
        var r = context.Request.GetBodyReader();
        var parent = r.ReadInt32();
        uint revision;
        IReadOnlyList<TrayMenuItem> items;
        lock (_gate)
        {
            revision = _revision;
            items = TrayMenu.Items(_now);
        }
        var w = context.CreateReplyWriter("u(ia{sv}av)");
        try
        {
            w.WriteUInt32(revision);
            w.WriteStructureStart();
            var item = items.FirstOrDefault(i => i.Id == parent);
            w.WriteInt32(item?.Id ?? 0);
            w.WriteDictionary(item is null ? new Dictionary<string, VariantValue> { ["children-display"] = VariantValue.String("submenu") } : ItemProperties(item));
            var children = w.WriteArrayStart(DBusType.Variant);
            if (item is null)
            {
                foreach (var child in items)
                {
                    var props = new Dict<string, VariantValue>();
                    foreach (var (k, v) in ItemProperties(child)) props.Add(k, v);
                    w.WriteVariant(VariantValue.Struct(VariantValue.Int32(child.Id), props.AsVariantValue(), VariantValue.ArrayOfVariant(Array.Empty<VariantValue>())));
                }
            }
            w.WriteArrayEnd(children);
            context.Reply(w.CreateMessage());
        }
        finally
        {
            w.Dispose();
        }
    }

    private void ReplyGroupProperties(MethodContext context)
    {
        var r = context.Request.GetBodyReader();
        var ids = r.ReadArrayOfInt32();
        var items = CurrentItems().Where(i => ids.Length == 0 || ids.Contains(i.Id)).ToList();
        var w = context.CreateReplyWriter("a(ia{sv})");
        try
        {
            var array = w.WriteArrayStart(DBusType.Struct);
            foreach (var item in items)
            {
                w.WriteStructureStart();
                w.WriteInt32(item.Id);
                w.WriteDictionary(ItemProperties(item));
            }
            w.WriteArrayEnd(array);
            context.Reply(w.CreateMessage());
        }
        finally
        {
            w.Dispose();
        }
    }

    private void HandleProperties(MethodContext context, string path, string? member)
    {
        var r = context.Request.GetBodyReader();
        var iface = r.ReadString();
        var props = path == ItemPath && iface == ItemIface ? ItemProps() : path == MenuPath && iface == MenuIface ? MenuProps() : new();
        switch (member)
        {
            case "Get":
            {
                var name = r.ReadString();
                if (!props.TryGetValue(name, out var value))
                {
                    context.ReplyError("org.freedesktop.DBus.Error.UnknownProperty", $"No property {iface}.{name}");
                    return;
                }
                using var w = context.CreateReplyWriter("v");
                w.WriteVariant(value);
                context.Reply(w.CreateMessage());
                return;
            }
            case "GetAll":
            {
                using var w = context.CreateReplyWriter("a{sv}");
                w.WriteDictionary(props);
                context.Reply(w.CreateMessage());
                return;
            }
            default:
                context.ReplyError("org.freedesktop.DBus.Error.PropertyReadOnly", "The tray's properties are read-only.");
                return;
        }
    }

    private Dictionary<string, VariantValue> ItemProps()
    {
        NowPlaying? now;
        lock (_gate) now = _now;
        var (title, description) = TrayMenu.ToolTip(now);
        var noPixmaps = new Array<Struct<int, int, Array<byte>>>();
        return new()
        {
            ["Category"] = VariantValue.String("ApplicationStatus"),
            ["Id"] = VariantValue.String("musicapp"),
            ["Title"] = VariantValue.String("MusicApp"),
            ["Status"] = VariantValue.String("Active"),
            ["WindowId"] = VariantValue.Int32(0),
            ["IconName"] = VariantValue.String(_iconName),
            ["IconThemePath"] = VariantValue.String(_iconThemePath ?? ""),
            ["IconPixmap"] = noPixmaps.AsVariantValue(),
            ["OverlayIconName"] = VariantValue.String(""),
            ["AttentionIconName"] = VariantValue.String(""),
            ["ToolTip"] = VariantValue.Struct(VariantValue.String(_iconName), noPixmaps.AsVariantValue(), VariantValue.String(title), VariantValue.String(description)),
            ["ItemIsMenu"] = VariantValue.Bool(false),
            ["Menu"] = VariantValue.ObjectPath(new ObjectPath(MenuPath)),
        };
    }

    private static Dictionary<string, VariantValue> MenuProps() => new()
    {
        ["Version"] = VariantValue.UInt32(3),
        ["TextDirection"] = VariantValue.String("ltr"),
        ["Status"] = VariantValue.String("normal"),
        ["IconThemePath"] = VariantValue.Array(Array.Empty<string>()),
    };

    private static void ReplyEmpty(MethodContext context)
    {
        if (context.NoReplyExpected) return;
        using var w = context.CreateReplyWriter(null!);
        context.Reply(w.CreateMessage());
    }

    public void Dispose()
    {
        DBusConnection? connection;
        IDisposable? watch;
        lock (_gate)
        {
            _disposed = true;
            connection = _connection;
            watch = _watch;
            _connection = null;
            _watch = null;
            _available = false;
        }
        watch?.Dispose();
        connection?.Dispose();
    }

    private static readonly ReadOnlyMemory<byte> ItemXml = Encoding.UTF8.GetBytes("""
        <interface name="org.kde.StatusNotifierItem">
          <method name="Activate"><arg name="x" type="i" direction="in"/><arg name="y" type="i" direction="in"/></method>
          <method name="SecondaryActivate"><arg name="x" type="i" direction="in"/><arg name="y" type="i" direction="in"/></method>
          <method name="ContextMenu"><arg name="x" type="i" direction="in"/><arg name="y" type="i" direction="in"/></method>
          <method name="Scroll"><arg name="delta" type="i" direction="in"/><arg name="orientation" type="s" direction="in"/></method>
          <signal name="NewTitle"/>
          <signal name="NewIcon"/>
          <signal name="NewToolTip"/>
          <signal name="NewStatus"><arg name="status" type="s"/></signal>
          <property name="Category" type="s" access="read"/>
          <property name="Id" type="s" access="read"/>
          <property name="Title" type="s" access="read"/>
          <property name="Status" type="s" access="read"/>
          <property name="WindowId" type="i" access="read"/>
          <property name="IconName" type="s" access="read"/>
          <property name="IconThemePath" type="s" access="read"/>
          <property name="IconPixmap" type="a(iiay)" access="read"/>
          <property name="OverlayIconName" type="s" access="read"/>
          <property name="AttentionIconName" type="s" access="read"/>
          <property name="ToolTip" type="(sa(iiay)ss)" access="read"/>
          <property name="ItemIsMenu" type="b" access="read"/>
          <property name="Menu" type="o" access="read"/>
        </interface>
        """);

    private static readonly ReadOnlyMemory<byte> MenuXml = Encoding.UTF8.GetBytes("""
        <interface name="com.canonical.dbusmenu">
          <method name="GetLayout"><arg type="i" direction="in"/><arg type="i" direction="in"/><arg type="as" direction="in"/><arg type="u" direction="out"/><arg type="(ia{sv}av)" direction="out"/></method>
          <method name="GetGroupProperties"><arg type="ai" direction="in"/><arg type="as" direction="in"/><arg type="a(ia{sv})" direction="out"/></method>
          <method name="GetProperty"><arg type="i" direction="in"/><arg type="s" direction="in"/><arg type="v" direction="out"/></method>
          <method name="Event"><arg type="i" direction="in"/><arg type="s" direction="in"/><arg type="v" direction="in"/><arg type="u" direction="in"/></method>
          <method name="EventGroup"><arg type="a(isvu)" direction="in"/><arg type="ai" direction="out"/></method>
          <method name="AboutToShow"><arg type="i" direction="in"/><arg type="b" direction="out"/></method>
          <method name="AboutToShowGroup"><arg type="ai" direction="in"/><arg type="ai" direction="out"/><arg type="ai" direction="out"/></method>
          <signal name="ItemsPropertiesUpdated"><arg type="a(ia{sv})"/><arg type="a(ias)"/></signal>
          <signal name="LayoutUpdated"><arg type="u"/><arg type="i"/></signal>
          <signal name="ItemActivationRequested"><arg type="i"/><arg type="u"/></signal>
          <property name="Version" type="u" access="read"/>
          <property name="TextDirection" type="s" access="read"/>
          <property name="Status" type="s" access="read"/>
          <property name="IconThemePath" type="as" access="read"/>
        </interface>
        """);
}
