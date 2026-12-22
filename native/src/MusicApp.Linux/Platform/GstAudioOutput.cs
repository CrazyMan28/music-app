using System.Runtime.InteropServices;
using MusicApp.Core.Playback;

namespace MusicApp.Linux.Platform;

/// <summary>
/// Audio through GStreamer's <c>playbin</c> (audio only, software volume). Plays whatever the installed
/// GStreamer plugins decode: Opus/WebM, M4A/AAC (gstreamer1.0-libav), MP3, FLAC, WAV.
/// <see cref="Ended"/> and <see cref="Failed"/> come from the bus watch, on the GLib main loop.
/// </summary>
public sealed partial class GstAudioOutput : IAudioOutput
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
    /// <summary>playbin has prerolled the current file (ASYNC_DONE); a seek before that is dropped, so it is held.</summary>
    private bool _prerolled;
    private readonly PendingSeek _pendingSeek = new();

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
            // Going to NULL also flushes the bus, so messages about the previous file are dropped.
            _playbin.SetState(Gst.State.Null);
            _playbin.SetProperty("uri", new GObject.Value(new Uri(Path.GetFullPath(filePath)).AbsoluteUri));
            _hasFile = true;
            _lastPosition = TimeSpan.Zero;
            _prerolled = false;
            _pendingSeek.Reset();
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
            // Before preroll playbin drops the seek ("Resume where you left off" seeks right after Open):
            // hold it until ASYNC_DONE.
            if (!_pendingSeek.Request(position, _prerolled)) return;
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
                return _pendingSeek.Position(_lastPosition); // a held seek is where it will play from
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
        if (message.Type.HasFlag(Gst.MessageType.AsyncDone))
        {
            lock (_gate)
            {
                if (!_hasFile || _source != source) return;
                _prerolled = true;
                if (_pendingSeek.TakeWhenSeekable(canSeek: true) is { } held)
                {
                    _playbin.SeekSimple(Gst.Format.Time, Gst.SeekFlags.Flush | Gst.SeekFlags.Accurate, held.Ticks * 100);
                    _lastPosition = held;
                }
            }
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

    [LibraryImport("libglib-2.0.so.0")]
    private static partial void g_free(IntPtr mem);

    public void Dispose()
    {
        lock (_gate)
        {
            if (_disposed) return;
            _disposed = true;
            _hasFile = false;
            _playbin.SetState(Gst.State.Null);
        }
        _bus.OnMessage -= OnBusMessage;
        _bus.RemoveSignalWatch();
        _bus.Dispose();
        _playbin.Dispose();
    }
}
