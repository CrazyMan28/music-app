using System.Runtime.InteropServices;
using MusicApp.Core.Playback;

namespace MusicApp.Linux.Platform;

/// <summary>
/// Audio through GStreamer's <c>playbin</c> (audio only, software volume). Plays whatever the installed
/// GStreamer plugins decode: Opus/WebM, M4A/AAC (gstreamer1.0-libav), MP3, FLAC, WAV.
/// <see cref="Ended"/> and <see cref="Failed"/> come from the bus watch, on the GLib main loop.
/// </summary>
/// <remarks>
/// Gapless: the file given to <see cref="Preload"/> is handed to playbin in its <c>about-to-finish</c>
/// signal, so it starts on the same stream with no gap. When it starts (STREAM_START), <see cref="Ended"/>
/// is raised for the old source, and the controller's <see cref="Open"/> of that file that follows takes
/// over the stream already playing instead of starting it again.
/// </remarks>
public sealed partial class GstAudioOutput : IPreloadingAudioOutput
{
    /// <summary>Overrides the audio sink with a GStreamer description, e.g. <c>fakesink</c> for tests without a sound card.</summary>
    public const string SinkVariable = "MUSICAPP_AUDIO_SINK";

    private static readonly object InitGate = new();
    private static bool _initialized;

    private readonly Gst.Element _playbin;
    private readonly Gst.Bus _bus;
    private readonly object _gate = new();
    private bool _hasFile;
    private long _source;
    private double _volume = 1;
    private TimeSpan _lastPosition;
    private bool _disposed;

    // Gapless. Guarded by _nextGate, never held while changing the pipeline's state: about-to-finish
    // runs on a streaming thread, which a state change waits for.
    private readonly object _nextGate = new();
    private string? _nextUri;      // what plays next, from Preload
    private string? _switchingTo;  // handed to playbin in about-to-finish, not started yet
    private string? _takeOver;     // started gaplessly; the next Open of it keeps the stream
    private long _switchedAt;
    private bool _justSwitched;    // Repeat One's rewind right after the change is a no-op
    private int _gaplessChanges;
    private GCHandle _self;
    private ulong _aboutToFinish;
    private string? _currentUri;

    public GstAudioOutput(string? audioSink = null)
    {
        InitializeGStreamer();
        _playbin = Gst.ElementFactory.Make("playbin", "musicapp-player")
            ?? throw new InvalidOperationException("GStreamer's playbin is missing. Install gstreamer1.0-plugins-base.");
        Gst.Functions.UtilSetObjectArg(_playbin, "flags", "audio+soft-volume");

        var sink = audioSink ?? Environment.GetEnvironmentVariable(SinkVariable);
        if (!string.IsNullOrWhiteSpace(sink))
            _playbin.SetProperty("audio-sink", new GObject.Value(Gst.Functions.ParseLaunch(sink)));

        _bus = _playbin.GetBus()!;
        _bus.AddSignalWatch();
        _bus.OnMessage += OnBusMessage;
        Volume = 1;

        _self = GCHandle.Alloc(this, GCHandleType.Weak);
        unsafe
        {
            _aboutToFinish = g_signal_connect_data(_playbin.Handle.DangerousGetHandle(), "about-to-finish",
                (IntPtr)(delegate* unmanaged<IntPtr, IntPtr, void>)&OnAboutToFinish, GCHandle.ToIntPtr(_self), IntPtr.Zero, 0);
        }
    }

    /// <summary>How many songs started gaplessly (tests).</summary>
    internal int GaplessChanges { get { lock (_nextGate) return _gaplessChanges; } }

    private static string ToUri(string filePath) => new Uri(Path.GetFullPath(filePath)).AbsoluteUri;

    public void Preload(string? filePath)
    {
        var uri = filePath is null ? null : ToUri(filePath);
        lock (_nextGate) _nextUri = uri;
    }

    [UnmanagedCallersOnly]
    private static void OnAboutToFinish(IntPtr playbin, IntPtr self)
    {
        try
        {
            if (GCHandle.FromIntPtr(self).Target is GstAudioOutput output) output.AboutToFinish();
        }
        catch (Exception e)
        {
            App.AppLog.Error("Error preparing the next song", e);
        }
    }

    /// <summary>On a streaming thread, shortly before the current file ends: queue the next one on the same stream.</summary>
    private void AboutToFinish()
    {
        string uri;
        lock (_nextGate)
        {
            if (_disposed || _nextUri is null) return;
            uri = _nextUri;
            _switchingTo = uri;
        }
        _playbin.SetProperty("uri", new GObject.Value(uri));
    }

    /// <summary>The queued file started (bus, main loop): the old source has ended.</summary>
    private void OnStreamStart()
    {
        long source;
        lock (_gate)
        {
            lock (_nextGate)
            {
                if (_switchingTo is null) return;
                _currentUri = _takeOver = _switchingTo;
                _switchingTo = null;
                _switchedAt = Environment.TickCount64;
                _justSwitched = true;
                _gaplessChanges++;
            }
            _lastPosition = TimeSpan.Zero;
            source = _source;
        }
        Ended?.Invoke(this, new AudioSourceEventArgs(source));
    }

    /// <summary>True when <paramref name="uri"/> is already playing after a gapless change (call under _gate).</summary>
    private bool TakeOver(string uri)
    {
        lock (_nextGate)
        {
            var take = _takeOver == uri && Environment.TickCount64 - _switchedAt < 5000;
            _takeOver = null;
            _switchingTo = null;
            _justSwitched = take && _justSwitched;
            return take;
        }
    }

    public event EventHandler<AudioSourceEventArgs>? Ended;
    public event EventHandler<AudioFailedEventArgs>? Failed;

    /// <summary>Loads GStreamer once per process.</summary>
    public static void InitializeGStreamer()
    {
        lock (InitGate)
        {
            if (_initialized) return;
            Gst.Module.Initialize();
            var args = Array.Empty<string>();
            Gst.Functions.Init(ref args);
            _initialized = true;
        }
    }

    public long Open(string filePath)
    {
        lock (_gate)
        {
            var uri = ToUri(filePath);
            if (TakeOver(uri) && _hasFile)
            {
                // Playing since the gapless change. Paused meanwhile (the sleep timer's "end of song"): from the top.
                _playbin.GetState(out var state, out var pending, 0);
                if (pending is Gst.State.Paused || (pending is Gst.State.VoidPending && state is Gst.State.Paused))
                {
                    _playbin.SeekSimple(Gst.Format.Time, Gst.SeekFlags.Flush | Gst.SeekFlags.Accurate, 0);
                    _lastPosition = TimeSpan.Zero;
                }
                return ++_source;
            }
            // Going to NULL also flushes the bus, so messages about the previous file are dropped.
            _playbin.SetState(Gst.State.Null);
            _playbin.SetProperty("uri", new GObject.Value(uri));
            _currentUri = uri;
            _hasFile = true;
            _lastPosition = TimeSpan.Zero;
            _playbin.SetState(Gst.State.Paused); // preroll, so Duration is known before Play
            return ++_source;
        }
    }

    public void Play()
    {
        lock (_gate)
        {
            if (_hasFile) _playbin.SetState(Gst.State.Playing);
        }
    }

    public void Pause()
    {
        lock (_gate)
        {
            if (_hasFile) _playbin.SetState(Gst.State.Paused);
        }
    }

    public void Seek(TimeSpan position)
    {
        lock (_gate)
        {
            if (!_hasFile) return;
            if (position < TimeSpan.Zero) position = TimeSpan.Zero;
            lock (_nextGate)
            {
                var rewindAfterChange = _justSwitched && position == TimeSpan.Zero;
                _justSwitched = false;
                _takeOver = null;
                if (rewindAfterChange) return; // Repeat One after a gapless restart: already at the top
            }
            _playbin.SeekSimple(Gst.Format.Time, Gst.SeekFlags.Flush | Gst.SeekFlags.Accurate, position.Ticks * 100);
            _lastPosition = position;
        }
    }

    public TimeSpan Position
    {
        get
        {
            lock (_gate)
            {
                if (!_hasFile) return TimeSpan.Zero;
                if (_playbin.QueryPosition(Gst.Format.Time, out var ns) && ns >= 0) _lastPosition = TimeSpan.FromTicks(ns / 100);
                return _lastPosition;
            }
        }
    }

    public TimeSpan Duration
    {
        get
        {
            lock (_gate)
            {
                return _hasFile && _playbin.QueryDuration(Gst.Format.Time, out var ns) && ns > 0
                    ? TimeSpan.FromTicks(ns / 100)
                    : TimeSpan.Zero;
            }
        }
    }

    public double Volume
    {
        get => _volume;
        set
        {
            _volume = Math.Clamp(double.IsNaN(value) ? 1 : value, 0, 1);
            _playbin.SetProperty("volume", new GObject.Value(_volume));
        }
    }

    private void OnBusMessage(Gst.Bus sender, Gst.Bus.MessageSignalArgs args)
    {
        var message = args.Message;
        long source;
        lock (_gate) source = _source;
        if (message.Type.HasFlag(Gst.MessageType.StreamStart))
        {
            OnStreamStart();
        }
        else if (message.Type.HasFlag(Gst.MessageType.Eos))
        {
            // playbin stays PLAYING after the end, so a rewind would play again: stop at the end like
            // Windows' MediaPlayer does. Repeat One seeks and plays explicitly.
            lock (_gate)
            {
                if (_hasFile) _playbin.SetState(Gst.State.Paused);
            }
            Ended?.Invoke(this, new AudioSourceEventArgs(source));
        }
        else if (message.Type.HasFlag(Gst.MessageType.Error))
        {
            var text = ParseError(message);
            lock (_gate)
            {
                if (_source != source) return; // a file opened meanwhile replaced the one that failed
                _playbin.SetState(Gst.State.Null);
                _hasFile = false;
            }
            Failed?.Invoke(this, new AudioFailedEventArgs(source, text));
        }
    }

    /// <summary>gst_message_parse_error is not in the generated bindings (out GError), so it is called directly.</summary>
    private static string ParseError(Gst.Message message)
    {
        var handle = message.Handle.DangerousGetHandle();
        gst_message_parse_error(handle, out var error, out var debug);
        try
        {
            var text = error != IntPtr.Zero ? Marshal.PtrToStringUTF8(Marshal.ReadIntPtr(error, 8)) : null;
            return string.IsNullOrWhiteSpace(text) ? "This file can't be played." : text;
        }
        finally
        {
            if (error != IntPtr.Zero) g_error_free(error);
            if (debug != IntPtr.Zero) g_free(debug);
        }
    }

    [LibraryImport("libgstreamer-1.0.so.0")]
    private static partial void gst_message_parse_error(IntPtr message, out IntPtr error, out IntPtr debug);

    [LibraryImport("libglib-2.0.so.0")]
    private static partial void g_error_free(IntPtr error);

    [LibraryImport("libgobject-2.0.so.0", StringMarshalling = StringMarshalling.Utf8)]
    private static partial ulong g_signal_connect_data(IntPtr instance, string signal, IntPtr handler, IntPtr data, IntPtr destroy, int flags);

    [LibraryImport("libgobject-2.0.so.0")]
    private static partial void g_signal_handler_disconnect(IntPtr instance, ulong id);

    [LibraryImport("libglib-2.0.so.0")]
    private static partial void g_free(IntPtr mem);

    public void Dispose()
    {
        lock (_gate)
        {
            if (_disposed) return;
            _hasFile = false;
            lock (_nextGate) _disposed = true;
            _playbin.SetState(Gst.State.Null);
        }
        if (_aboutToFinish != 0) g_signal_handler_disconnect(_playbin.Handle.DangerousGetHandle(), _aboutToFinish);
        if (_self.IsAllocated) _self.Free();
        _bus.OnMessage -= OnBusMessage;
        _bus.RemoveSignalWatch();
        _bus.Dispose();
        _playbin.Dispose();
    }
}
