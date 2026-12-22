using System.Text;
using MusicApp.Core.Playback;
using Tmds.DBus.Protocol;

namespace MusicApp.Linux.Platform;

/// <summary>
/// MPRIS 2 on the D-Bus session bus as <c>org.mpris.MediaPlayer2.musicapp</c>: keyboard and headset
/// media keys, the GNOME top-bar media widget and KDE's media applet see and control MusicApp.
/// Never throws into the caller: a missing session bus only means no media keys (see <see cref="Ready"/>).
/// </summary>
public sealed class MprisMediaControls : ISystemMediaControls, IPathMethodHandler
{
    public const string BusName = "org.mpris.MediaPlayer2.musicapp";
    public const string ObjectPath = "/org/mpris/MediaPlayer2";
    private const string RootIface = "org.mpris.MediaPlayer2";
    private const string PlayerIface = "org.mpris.MediaPlayer2.Player";
    private const string PropertiesIface = "org.freedesktop.DBus.Properties";

    private readonly object _gate = new();
    private DBusConnection? _connection;
    private NowPlaying? _now;
    private bool _disposed;

    private readonly Func<TimeSpan>? _livePosition;
    private Func<double>? _getVolume;
    private Action<double>? _setVolume;
    private IMprisPlayer? _player;
    private bool _shuffle;
    private RepeatMode _repeat;
    private TimeSpan _lastPosition;
    private long _lastUpdateTicks;

    /// <param name="busAddress">The bus to use; the user's session bus by default.</param>
    /// <param name="livePosition">Reads the playing position now (the audio output's clock).</param>
    public MprisMediaControls(string? busAddress = null, Func<TimeSpan>? livePosition = null)
    {
        _livePosition = livePosition;
        Ready = StartAsync(busAddress ?? DBusAddress.Session);
    }

    public event EventHandler<MediaButton>? ButtonPressed;

    /// <summary>The desktop asked to bring the window to the front (clicking the media widget).</summary>
    public event EventHandler? RaiseRequested;

    /// <summary>The desktop asked the app to quit.</summary>
    public event EventHandler? QuitRequested;

    /// <summary>Completes once the service is on the bus; faults when there is no session bus.</summary>
    public Task Ready { get; }

    /// <summary>The bus name actually owned (another MusicApp may already own <see cref="BusName"/>).</summary>
    public string? OwnedName { get; private set; }

    string IPathMethodHandler.Path => ObjectPath;
    bool IPathMethodHandler.HandlesChildPaths => false;

    private async Task StartAsync(string? address)
    {
        if (string.IsNullOrEmpty(address)) throw new InvalidOperationException("No D-Bus session bus (DBUS_SESSION_BUS_ADDRESS is not set).");
        var connection = new DBusConnection(address);
        await connection.ConnectAsync().ConfigureAwait(false);
        connection.AddMethodHandler(this);
        var name = BusName;
        if (!await connection.TryRequestNameAsync(name, RequestNameOptions.None).ConfigureAwait(false))
        {
            name = $"{BusName}.instance{Environment.ProcessId}";
            await connection.RequestNameAsync(name, RequestNameOptions.None).ConfigureAwait(false);
        }
        lock (_gate)
        {
            if (_disposed) { connection.Dispose(); return; }
            _connection = connection;
            OwnedName = name;
        }
    }

    /// <summary>
    /// Lets the desktop seek, and read and set volume, shuffle and repeat (CanSeek is false until this is called).
    /// </summary>
    public void ConnectPlayer(IMprisPlayer player)
    {
        bool canSeekChanged;
        bool canSeek;
        lock (_gate)
        {
            canSeekChanged = _player is null && _now is not null;
            canSeek = CanSeek(player, _now);
            _player = player;
            _getVolume = () => player.Volume;
            _setVolume = v => player.Volume = v;
            _shuffle = player.Shuffle;
            _repeat = player.Repeat;
        }
        if (canSeekChanged) Signal(new Dictionary<string, VariantValue> { ["CanSeek"] = VariantValue.Bool(canSeek) });
    }

    private static bool CanSeek(IMprisPlayer? player, NowPlaying? now) => player is not null && now is not null;

    /// <summary>Gives the downloaded cover for an artwork URL, or null while it is not there.</summary>
    public Func<string, string?>? CachedArt { get; set; }

    /// <summary>The cover finished downloading: tells the desktop again, now with the local file.</summary>
    public void RefreshMetadata()
    {
        NowPlaying? now;
        lock (_gate) now = _now;
        Signal(new Dictionary<string, VariantValue> { ["Metadata"] = ToVariant(Metadata(now)) });
    }

    private IReadOnlyDictionary<string, object> Metadata(NowPlaying? now) =>
        MprisModel.Metadata(now, now?.ArtworkUrl is { } url ? CachedArt?.Invoke(url) : null);

    /// <summary>Lets the desktop read and set the player's volume (0..1).</summary>
    public void ConnectVolume(Func<double> get, Action<double> set)
    {
        lock (_gate)
        {
            _getVolume = get;
            _setVolume = set;
        }
    }

    public void Update(NowPlaying? nowPlaying)
    {
        var changed = new Dictionary<string, VariantValue>();
        long? seeked = null;
        lock (_gate)
        {
            var before = _now;
            _now = nowPlaying;
            if (CanSeek(_player, before) != CanSeek(_player, nowPlaying))
                changed["CanSeek"] = VariantValue.Bool(CanSeek(_player, nowPlaying));
            if (MprisModel.PlaybackStatus(before) != MprisModel.PlaybackStatus(nowPlaying))
                changed["PlaybackStatus"] = VariantValue.String(MprisModel.PlaybackStatus(nowPlaying));
            if (before?.Song != nowPlaying?.Song || before?.Duration != nowPlaying?.Duration)
                changed["Metadata"] = ToVariant(Metadata(nowPlaying));
            if (_player is { } player)
            {
                if (player.Shuffle != _shuffle) changed["Shuffle"] = VariantValue.Bool(_shuffle = player.Shuffle);
                if (player.Repeat != _repeat) changed["LoopStatus"] = VariantValue.String(MprisModel.LoopStatus(_repeat = player.Repeat));
            }
            // The position is not signalled as it moves, only when it jumps (a seek in the app): Seeked.
            var nowTicks = Environment.TickCount64;
            if (before is not null && nowPlaying is not null && before.Song.Id == nowPlaying.Song.Id)
            {
                var expected = _lastPosition + (before.IsPlaying ? TimeSpan.FromMilliseconds(nowTicks - _lastUpdateTicks) : TimeSpan.Zero);
                if ((nowPlaying.Position - expected).Duration() > TimeSpan.FromSeconds(1.5)) seeked = MprisModel.PositionMicros(nowPlaying);
            }
            _lastPosition = nowPlaying?.Position ?? TimeSpan.Zero;
            _lastUpdateTicks = nowTicks;
        }
        if (changed.Count > 0) Signal(changed);
        if (seeked is { } position) SignalSeeked(position);
    }

    private void Signal(Dictionary<string, VariantValue> changed)
    {
        DBusConnection? connection;
        lock (_gate) connection = _connection;
        if (connection is null) return;
        var w = connection.GetMessageWriter();
        try
        {
            w.WriteSignalHeader(null, ObjectPath, PropertiesIface, "PropertiesChanged", "sa{sv}as");
            w.WriteString(PlayerIface);
            WriteDictionary(ref w, changed);
            w.WriteArray(Array.Empty<string>());
            connection.TrySendMessage(w.CreateMessage());
        }
        finally
        {
            w.Dispose();
        }
    }

    private void SignalSeeked(long micros)
    {
        DBusConnection? connection;
        lock (_gate) connection = _connection;
        if (connection is null) return;
        using var w = connection.GetMessageWriter();
        w.WriteSignalHeader(null, ObjectPath, PlayerIface, "Seeked", "x");
        w.WriteInt64(micros);
        connection.TrySendMessage(w.CreateMessage());
    }

    /// <summary>Seeks for the desktop, then says where it went (Seeked), as the spec asks.</summary>
    private void SeekFor(MethodContext context, string member)
    {
        IMprisPlayer? player;
        NowPlaying? now;
        lock (_gate)
        {
            player = _player;
            now = _now;
        }
        var reader = context.Request.GetBodyReader();
        if (player is not null && now is not null)
        {
            if (_livePosition is not null) now = now with { Position = _livePosition() };
            if (member == "Seek")
            {
                if (MprisModel.SeekTarget(now, reader.ReadInt64()) is { } target) Seek(player, target);
                else player.Next();
            }
            else if (MprisModel.SetPositionTarget(now, reader.ReadObjectPathAsString(), reader.ReadInt64()) is { } target)
            {
                Seek(player, target);
            }
        }
        ReplyEmpty(context);
    }

    private void Seek(IMprisPlayer player, TimeSpan target)
    {
        // Expected before the player reports the jump (in Update, often during Seek), so only this signals it.
        lock (_gate)
        {
            _lastPosition = target;
            _lastUpdateTicks = Environment.TickCount64;
        }
        player.Seek(target);
        SignalSeeked((long)(target.TotalMilliseconds * 1000));
    }

    public ValueTask HandleMethodAsync(MethodContext context)
    {
        var request = context.Request;
        var iface = request.InterfaceAsString;
        var member = request.MemberAsString;

        if (context.IsDBusIntrospectRequest)
        {
            context.ReplyIntrospectXml([IntrospectionXml.DBusProperties, IntrospectionXml.DBusIntrospectable, IntrospectionXml.DBusPeer, RootXml, PlayerXml], Array.Empty<string>());
            return ValueTask.CompletedTask;
        }

        switch (iface)
        {
            case PropertiesIface:
                HandleProperties(context, member);
                break;
            case RootIface when member == "Raise":
                RaiseRequested?.Invoke(this, EventArgs.Empty);
                ReplyEmpty(context);
                break;
            case RootIface when member == "Quit":
                QuitRequested?.Invoke(this, EventArgs.Empty);
                ReplyEmpty(context);
                break;
            case PlayerIface when MprisModel.ButtonFor(member ?? "") is { } button:
                ButtonPressed?.Invoke(this, button);
                ReplyEmpty(context);
                break;
            case PlayerIface when member is "Seek" or "SetPosition":
                SeekFor(context, member);
                break;
            case PlayerIface when member == "OpenUri":
                ReplyEmpty(context); // no URI schemes are supported; accepted and ignored as the spec allows.
                break;
            default:
                context.ReplyUnknownMethodError();
                break;
        }
        return ValueTask.CompletedTask;
    }

    private void HandleProperties(MethodContext context, string? member)
    {
        var reader = context.Request.GetBodyReader();
        switch (member)
        {
            case "Get":
            {
                var iface = reader.ReadString();
                var name = reader.ReadString();
                if (!Properties(iface).TryGetValue(name, out var value))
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
                var iface = reader.ReadString();
                var w = context.CreateReplyWriter("a{sv}");
                try
                {
                    WriteDictionary(ref w, Properties(iface));
                    context.Reply(w.CreateMessage());
                }
                finally
                {
                    w.Dispose();
                }
                return;
            }
            case "Set":
            {
                var iface = reader.ReadString();
                var name = reader.ReadString();
                var value = reader.ReadVariantValue();
                Action<double>? setVolume;
                IMprisPlayer? player;
                lock (_gate)
                {
                    setVolume = _setVolume;
                    player = _player;
                }
                if (iface == PlayerIface)
                {
                    if (name == "Volume" && value.Type == VariantValueType.Double && setVolume is not null)
                        setVolume(Math.Clamp(value.GetDouble(), 0, 1));
                    else if (name == "Shuffle" && value.Type == VariantValueType.Bool && player is not null)
                        player.Shuffle = value.GetBool();
                    else if (name == "LoopStatus" && value.Type == VariantValueType.String && player is not null
                             && MprisModel.RepeatFor(value.GetString()) is { } repeat)
                        player.Repeat = repeat;
                }
                ReplyEmpty(context); // Rate is fixed at 1, as a player may.
                return;
            }
            default:
                context.ReplyUnknownMethodError();
                return;
        }
    }

    private Dictionary<string, VariantValue> Properties(string iface)
    {
        if (iface == RootIface)
        {
            return new()
            {
                ["CanQuit"] = VariantValue.Bool(true),
                ["CanRaise"] = VariantValue.Bool(true),
                ["HasTrackList"] = VariantValue.Bool(false),
                ["Identity"] = VariantValue.String("MusicApp"),
                ["DesktopEntry"] = VariantValue.String("io.github.crazyman28.MusicApp"),
                ["SupportedUriSchemes"] = VariantValue.Array(Array.Empty<string>()),
                ["SupportedMimeTypes"] = VariantValue.Array(Array.Empty<string>()),
            };
        }
        if (iface != PlayerIface) return new();

        NowPlaying? now;
        Func<double>? getVolume;
        IMprisPlayer? player;
        lock (_gate)
        {
            now = _now;
            getVolume = _getVolume;
            player = _player;
        }
        // Position is never signalled (the spec says so): read it live, not from the last Update.
        if (now is not null && _livePosition is not null) now = now with { Position = _livePosition() };
        return new()
        {
            ["PlaybackStatus"] = VariantValue.String(MprisModel.PlaybackStatus(now)),
            ["LoopStatus"] = VariantValue.String(MprisModel.LoopStatus(player?.Repeat ?? RepeatMode.Off)),
            ["Rate"] = VariantValue.Double(1),
            ["Shuffle"] = VariantValue.Bool(player?.Shuffle ?? false),
            ["Metadata"] = ToVariant(Metadata(now)),
            ["Volume"] = VariantValue.Double(getVolume?.Invoke() ?? 1),
            ["Position"] = VariantValue.Int64(MprisModel.PositionMicros(now)),
            ["MinimumRate"] = VariantValue.Double(1),
            ["MaximumRate"] = VariantValue.Double(1),
            ["CanGoNext"] = VariantValue.Bool(true),
            ["CanGoPrevious"] = VariantValue.Bool(true),
            ["CanPlay"] = VariantValue.Bool(true),
            ["CanPause"] = VariantValue.Bool(true),
            ["CanSeek"] = VariantValue.Bool(CanSeek(player, now)),
            ["CanControl"] = VariantValue.Bool(true),
        };
    }

    private static void ReplyEmpty(MethodContext context)
    {
        if (context.NoReplyExpected) return;
        using var w = context.CreateReplyWriter(null!);
        context.Reply(w.CreateMessage());
    }

    private static void WriteDictionary(ref MessageWriter w, IReadOnlyDictionary<string, VariantValue> values)
    {
        var start = w.WriteDictionaryStart();
        foreach (var (key, value) in values)
        {
            w.WriteDictionaryEntryStart();
            w.WriteString(key);
            w.WriteVariant(value);
        }
        w.WriteDictionaryEnd(start);
    }

    private static VariantValue ToVariant(IReadOnlyDictionary<string, object> values)
    {
        var dict = new Dict<string, VariantValue>();
        foreach (var (key, value) in values)
        {
            dict.Add(key, value switch
            {
                string s => VariantValue.String(s),
                string[] a => VariantValue.Array(a),
                long l => VariantValue.Int64(l),
                MprisObjectPath p => VariantValue.ObjectPath(new ObjectPath(p.Value)),
                _ => throw new NotSupportedException(value.GetType().Name),
            });
        }
        return dict.AsVariantValue();
    }

    public void Dispose()
    {
        DBusConnection? connection;
        lock (_gate)
        {
            _disposed = true;
            connection = _connection;
            _connection = null;
        }
        connection?.Dispose();
    }

    private static readonly ReadOnlyMemory<byte> RootXml = Encoding.UTF8.GetBytes("""
        <interface name="org.mpris.MediaPlayer2">
          <method name="Raise"/>
          <method name="Quit"/>
          <property name="CanQuit" type="b" access="read"/>
          <property name="CanRaise" type="b" access="read"/>
          <property name="HasTrackList" type="b" access="read"/>
          <property name="Identity" type="s" access="read"/>
          <property name="DesktopEntry" type="s" access="read"/>
          <property name="SupportedUriSchemes" type="as" access="read"/>
          <property name="SupportedMimeTypes" type="as" access="read"/>
        </interface>
        """);

    private static readonly ReadOnlyMemory<byte> PlayerXml = Encoding.UTF8.GetBytes("""
        <interface name="org.mpris.MediaPlayer2.Player">
          <method name="Next"/>
          <method name="Previous"/>
          <method name="Pause"/>
          <method name="PlayPause"/>
          <method name="Stop"/>
          <method name="Play"/>
          <method name="Seek"><arg name="Offset" type="x" direction="in"/></method>
          <method name="SetPosition"><arg name="TrackId" type="o" direction="in"/><arg name="Position" type="x" direction="in"/></method>
          <method name="OpenUri"><arg name="Uri" type="s" direction="in"/></method>
          <signal name="Seeked"><arg name="Position" type="x"/></signal>
          <property name="PlaybackStatus" type="s" access="read"/>
          <property name="LoopStatus" type="s" access="readwrite"/>
          <property name="Rate" type="d" access="readwrite"/>
          <property name="Shuffle" type="b" access="readwrite"/>
          <property name="Metadata" type="a{sv}" access="read"/>
          <property name="Volume" type="d" access="readwrite"/>
          <property name="Position" type="x" access="read"/>
          <property name="MinimumRate" type="d" access="read"/>
          <property name="MaximumRate" type="d" access="read"/>
          <property name="CanGoNext" type="b" access="read"/>
          <property name="CanGoPrevious" type="b" access="read"/>
          <property name="CanPlay" type="b" access="read"/>
          <property name="CanPause" type="b" access="read"/>
          <property name="CanSeek" type="b" access="read"/>
          <property name="CanControl" type="b" access="read"/>
        </interface>
        """);
}
