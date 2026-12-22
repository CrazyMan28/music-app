using System.Runtime.InteropServices;
using MusicApp.Core.Playback;

namespace MusicApp.Linux.Platform;

/// <summary>
/// Audio through GStreamer's <c>playbin</c> (audio only, software volume). Plays whatever the installed
/// GStreamer plugins decode: Opus/WebM, M4A/AAC (gstreamer1.0-libav), MP3, FLAC, WAV.
/// <see cref="Ended"/> and <see cref="Failed"/> come from the bus watch, on the GLib main loop.
/// </summary>
/// <remarks>
/// <para>
/// Gapless: the file given to <see cref="Preload"/> is handed to playbin in its <c>about-to-finish</c>
/// signal, so it starts on the same stream with no gap. When it starts (STREAM_START), <see cref="Ended"/>
/// is raised for the old source, and the controller's <see cref="Open"/> of that file that follows takes
/// over the stream already playing instead of starting it again.
/// </para>
/// <para>
/// Crossfade: with <see cref="Crossfade"/> &gt; 0 a second playbin starts the preloaded file that long
/// before the current one ends; a timer mixes the two with <see cref="Playback.Crossfade.Gains"/> and drops
/// the old one when it is done. <see cref="Ended"/> is raised for the old source when the overlap starts and
/// the following <see cref="Open"/> takes over the new playbin. A song shorter than two overlaps, and a
/// pause or seek during one, fall back to a plain (gapless) change.
/// </para>
/// </remarks>
public sealed partial class GstAudioOutput : ICrossfadeAudioOutput
{
    /// <summary>Overrides the audio sink with a GStreamer description, e.g. <c>fakesink</c> for tests without a sound card.</summary>
    public const string SinkVariable = "MUSICAPP_AUDIO_SINK";

    private static readonly TimeSpan FadeTick = TimeSpan.FromMilliseconds(50);
    private static readonly object InitGate = new();
    private static bool _initialized;

    private readonly string? _sink;
    private readonly object _gate = new();
    private Pipeline _main;
    private bool _hasFile;
    private bool _playing;
    private long _source;
    private double _volume = 1;
    private TimeSpan _lastPosition;
    private bool _disposed;
    /// <summary>playbin has prerolled the current file (ASYNC_DONE); a seek before that is dropped, so it is held.</summary>
    private bool _prerolled;
    private readonly PendingSeek _pendingSeek = new();

    // Crossfade (under _gate).
    private TimeSpan _crossfade;
    private Pipeline? _fading;     // the old song, fading out
    private double _fadingVolume;  // its volume when the overlap started
    private TimeSpan _fadeLength;
    private double _incomingGain = 1;
    private double _outgoingGain = 1;
    private readonly Timer _fadeTimer;

    // Gapless. Guarded by _nextGate, never held while changing a pipeline's state: about-to-finish
    // runs on a streaming thread, which a state change waits for. Lock order: _gate, then _nextGate.
    private readonly object _nextGate = new();
    private IntPtr _mainHandle;
    private string? _nextUri;      // what plays next, from Preload
    private string? _switchingTo;  // handed to playbin in about-to-finish, not started yet
    private string? _takeOver;     // started (gapless or crossfading); the next Open of it keeps the stream
    private long _switchedAt;
    private bool _justSwitched;    // Repeat One's rewind right after the change is a no-op
    private const long RewindWindowMs = 1500;
    private int _gaplessChanges;
    private bool _closed;
    private bool _willCrossfade;   // the current song is long enough to crossfade into the next
    private GCHandle _self;

    public GstAudioOutput(string? audioSink = null)
    {
        InitializeGStreamer();
        _sink = audioSink ?? Environment.GetEnvironmentVariable(SinkVariable);
        _self = GCHandle.Alloc(this, GCHandleType.Weak);
        _main = CreatePipeline();
        _mainHandle = _main.Handle;
        _fadeTimer = new Timer(_ => FadeStep(), null, Timeout.InfiniteTimeSpan, Timeout.InfiniteTimeSpan);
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

    /// <summary>A playbin with its bus watch and about-to-finish handler.</summary>
    private sealed class Pipeline : IDisposable
    {
        public required Gst.Element Playbin { get; init; }
        public required Gst.Bus Bus { get; init; }
        public required GObject.SignalHandler<Gst.Bus, Gst.Bus.MessageSignalArgs> OnMessage { get; init; }
        public ulong AboutToFinish { get; set; }
        public IntPtr Handle => Playbin.Handle.DangerousGetHandle();

        /// <summary>The volume last set.</summary>
        public double Volume { get; private set; } = 1;

        public void SetVolume(double volume)
        {
            Volume = Math.Clamp(volume, 0, 1);
            Playbin.SetProperty("volume", new GObject.Value(Volume));
        }

        public TimeSpan? QueryPosition() => Playbin.QueryPosition(Gst.Format.Time, out var ns) && ns >= 0 ? TimeSpan.FromTicks(ns / 100) : null;

        public TimeSpan QueryDuration() => Playbin.QueryDuration(Gst.Format.Time, out var ns) && ns > 0 ? TimeSpan.FromTicks(ns / 100) : TimeSpan.Zero;

        public void Dispose()
        {
            Playbin.SetState(Gst.State.Null);
            if (AboutToFinish != 0) g_signal_handler_disconnect(Handle, AboutToFinish);
            Bus.OnMessage -= OnMessage;
            Bus.RemoveSignalWatch();
            Bus.Dispose();
            Playbin.Dispose();
        }
    }

    private Pipeline CreatePipeline()
    {
        var playbin = Gst.ElementFactory.Make("playbin", null)
            ?? throw new InvalidOperationException("GStreamer's playbin is missing. Install gstreamer1.0-plugins-base.");
        Gst.Functions.UtilSetObjectArg(playbin, "flags", "audio+soft-volume");
        if (!string.IsNullOrWhiteSpace(_sink))
            playbin.SetProperty("audio-sink", new GObject.Value(Gst.Functions.ParseLaunch(_sink)));
        var bus = playbin.GetBus()!;
        bus.AddSignalWatch();
        Pipeline? pipeline = null;
        GObject.SignalHandler<Gst.Bus, Gst.Bus.MessageSignalArgs> handler = (_, args) => OnBusMessage(pipeline!, args.Message);
        pipeline = new Pipeline { Playbin = playbin, Bus = bus, OnMessage = handler };
        bus.OnMessage += handler;
        unsafe
        {
            pipeline.AboutToFinish = g_signal_connect_data(pipeline.Handle, "about-to-finish",
                (IntPtr)(delegate* unmanaged<IntPtr, IntPtr, void>)&OnAboutToFinish, GCHandle.ToIntPtr(_self), IntPtr.Zero, 0);
        }
        return pipeline;
    }

    /// <summary>How many songs started gaplessly (tests).</summary>
    internal int GaplessChanges { get { lock (_nextGate) return _gaplessChanges; } }

    /// <summary>Two songs are playing, the old one fading out (tests).</summary>
    internal bool IsCrossfading { get { lock (_gate) return _fading is not null; } }

    /// <summary>The mix during an overlap (tests).</summary>
    internal (double Outgoing, double Incoming)? FadeGains
    {
        get { lock (_gate) return _fading is null ? null : (_outgoingGain, _incomingGain); }
    }

    /// <summary>The volume the playing playbin is set to (tests).</summary>
    internal double PlaybinVolume
    {
        get
        {
            lock (_gate) return _main.Volume;
        }
    }

    private static string ToUri(string filePath) => new Uri(Path.GetFullPath(filePath)).AbsoluteUri;

    public TimeSpan Crossfade
    {
        get { lock (_gate) return _crossfade; }
        set
        {
            lock (_gate)
            {
                _crossfade = value < TimeSpan.Zero ? TimeSpan.Zero : value;
                // Off: the current song changes gaplessly again (about-to-finish no longer leaves it to the timer).
                if (_crossfade == TimeSpan.Zero) lock (_nextGate) _willCrossfade = false;
                UpdateFadeTimer();
            }
        }
    }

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
            if (GCHandle.FromIntPtr(self).Target is GstAudioOutput output) output.AboutToFinish(playbin);
        }
        catch (Exception e)
        {
            App.AppLog.Error("Error preparing the next song", e);
        }
    }

    /// <summary>On a streaming thread, shortly before the current file ends: queue the next one on the same stream.</summary>
    private void AboutToFinish(IntPtr playbin)
    {
        string uri;
        lock (_nextGate)
        {
            // A song fading out just ends; the incoming one is already playing.
            // A song fading out just ends; the incoming one is already playing. A song that will crossfade
            // leaves the change to the fade timer (this fires as soon as the file is read, often seconds early).
            if (_closed || playbin != _mainHandle || _nextUri is null || _takeOver is not null || _willCrossfade) return;
            uri = _nextUri;
            _switchingTo = uri;
        }
        using var value = new GObject.Value(uri);
        // Not _main.Playbin: _main may only be read under _gate, which a state change may hold while waiting for this thread.
        g_object_set_property(playbin, "uri", value.Handle.DangerousGetHandle());
    }

    /// <summary>The queued file started (bus, main loop): the old source has ended.</summary>
    private void OnStreamStart(Pipeline pipeline)
    {
        long source;
        lock (_gate)
        {
            if (pipeline != _main) return;
            var current = CurrentUri(pipeline);
            lock (_nextGate)
            {
                // Only the start of the file handed over in about-to-finish is the change.
                if (_switchingTo is null || (current is not null && current != _switchingTo)) return;
                _takeOver = _switchingTo;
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

    private static string? CurrentUri(Pipeline pipeline)
    {
        using var value = new GObject.Value(GObject.Type.String);
        pipeline.Playbin.GetProperty("current-uri", value);
        return value.GetString();
    }

    /// <summary>True when <paramref name="uri"/> is already playing after a gapless change or crossfade. Call under _gate.</summary>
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

    public long Open(string filePath)
    {
        lock (_gate)
        {
            var uri = ToUri(filePath);
            if (TakeOver(uri) && _hasFile)
            {
                // Playing since the change. Paused meanwhile (the sleep timer's "end of song"): from the top.
                if (!_playing)
                {
                    _main.Playbin.SeekSimple(Gst.Format.Time, Gst.SeekFlags.Flush | Gst.SeekFlags.Accurate, 0);
                    _lastPosition = TimeSpan.Zero;
                }
                return ++_source;
            }
            StopFade();
            lock (_nextGate)
            {
                _willCrossfade = false;
                _justSwitched = false;
            }
            // Going to NULL also flushes the bus, so messages about the previous file are dropped.
            _main.Playbin.SetState(Gst.State.Null);
            _main.Playbin.SetProperty("uri", new GObject.Value(uri));
            _hasFile = true;
            _playing = false;
            _lastPosition = TimeSpan.Zero;
            _prerolled = false;
            _pendingSeek.Reset();
            _main.Playbin.SetState(Gst.State.Paused); // preroll, so Duration is known before Play
            return ++_source;
        }
    }

    public void Play()
    {
        lock (_gate)
        {
            if (!_hasFile) return;
            _main.Playbin.SetState(Gst.State.Playing);
            _fading?.Playbin.SetState(Gst.State.Playing);
            _playing = true;
            UpdateFadeTimer();
        }
    }

    public void Pause()
    {
        lock (_gate)
        {
            if (!_hasFile) return;
            StopFade(); // the old song does not wait, paused, to fade out later
            _main.Playbin.SetState(Gst.State.Paused);
            _playing = false;
            UpdateFadeTimer();
        }
    }

    public void Seek(TimeSpan position)
    {
        lock (_gate)
        {
            if (!_hasFile) return;
            if (position < TimeSpan.Zero) position = TimeSpan.Zero;
            var nearTop = position == TimeSpan.Zero && (_main.QueryPosition() ?? TimeSpan.Zero) < TimeSpan.FromMilliseconds(RewindWindowMs);
            lock (_nextGate)
            {
                // Only right after the change (Repeat One's rewind on Ended); later a rewind is a real seek.
                var rewindAfterChange = _justSwitched && nearTop && Environment.TickCount64 - _switchedAt < RewindWindowMs;
                _justSwitched = false;
                _takeOver = null;
                if (rewindAfterChange) return; // Repeat One after a gapless restart: already at the top
            }
            // Before preroll playbin drops the seek ("Resume where you left off" seeks right after Open):
            // hold it until ASYNC_DONE.
            if (!_pendingSeek.Request(position, _prerolled)) return;
            StopFade();
            _main.Playbin.SeekSimple(Gst.Format.Time, Gst.SeekFlags.Flush | Gst.SeekFlags.Accurate, position.Ticks * 100);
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
                if (_main.QueryPosition() is { } p) _lastPosition = p;
                return _pendingSeek.Position(_lastPosition); // a held seek is where it will play from
            }
        }
    }

    public TimeSpan Duration
    {
        get
        {
            lock (_gate) return _hasFile ? _main.QueryDuration() : TimeSpan.Zero;
        }
    }

    public double Volume
    {
        get { lock (_gate) return _volume; }
        set
        {
            lock (_gate)
            {
                _volume = Math.Clamp(double.IsNaN(value) ? 1 : value, 0, 1);
                _main.SetVolume(_volume * _incomingGain);
            }
        }
    }

    /// <summary>Runs the fade timer only while it has work: a crossfade setting and music playing. Call under _gate.</summary>
    private void UpdateFadeTimer()
    {
        if (_disposed) return;
        var run = _fading is not null || (_crossfade > TimeSpan.Zero && _playing);
        _fadeTimer.Change(run ? FadeTick : Timeout.InfiniteTimeSpan, run ? FadeTick : Timeout.InfiniteTimeSpan);
    }

    /// <summary>On the timer: starts the overlap when the current song is that close to its end, and mixes during it.</summary>
    private void FadeStep()
    {
        long endedSource;
        lock (_gate)
        {
            if (_disposed) return;
            if (_fading is not null)
            {
                Mix();
                return;
            }
            if (!StartOverlap(out endedSource)) return;
        }
        // This runs on a timer thread; Ended is raised on the main loop like every other event of this class.
        GLib.Functions.IdleAdd(GLib.Constants.PRIORITY_DEFAULT, () =>
        {
            bool disposed;
            lock (_gate) disposed = _disposed;
            if (!disposed) Ended?.Invoke(this, new AudioSourceEventArgs(endedSource));
            return false;
        });
    }

    /// <summary>Call under _gate.</summary>
    private bool StartOverlap(out long endedSource)
    {
        endedSource = 0;
        string next;
        lock (_nextGate)
        {
            if (_crossfade <= TimeSpan.Zero || !_hasFile || !_playing) return _willCrossfade = false;
            if (_nextUri is null || _switchingTo is not null || _takeOver is not null) return false;
            next = _nextUri;
        }
        var duration = _main.QueryDuration();
        var eligible = duration > TimeSpan.Zero && duration >= _crossfade * 2; // too short: gapless instead
        lock (_nextGate) _willCrossfade = eligible;
        if (!eligible) return false;
        if (_main.QueryPosition() is not { } position) return false;
        var left = duration - position;
        if (left > _crossfade || left <= FadeTick) return false;

        var incoming = CreatePipeline();
        incoming.Playbin.SetProperty("uri", new GObject.Value(next));
        incoming.SetVolume(0);
        incoming.Playbin.SetState(Gst.State.Playing);
        _fading = _main;
        _fadingVolume = _volume;
        _fadeLength = left;
        _incomingGain = 0;
        _outgoingGain = 1;
        _main = incoming;
        _lastPosition = TimeSpan.Zero;
        lock (_nextGate)
        {
            _mainHandle = incoming.Handle;
            _takeOver = next;
            _switchedAt = Environment.TickCount64;
            _justSwitched = true;
            _willCrossfade = false;
        }
        endedSource = _source;
        UpdateFadeTimer();
        return true;
    }

    /// <summary>Call under _gate with an overlap running.</summary>
    private void Mix()
    {
        var fading = _fading!;
        var duration = fading.QueryDuration();
        var left = duration > TimeSpan.Zero && fading.QueryPosition() is { } p ? duration - p : TimeSpan.Zero;
        var (outgoing, incoming) = MusicApp.Core.Playback.Crossfade.Gains(left, _fadeLength);
        if (left <= TimeSpan.Zero || outgoing <= 0.001)
        {
            StopFade();
            return;
        }
        _outgoingGain = outgoing;
        _incomingGain = incoming;
        fading.SetVolume(_fadingVolume * outgoing);
        _main.SetVolume(_volume * incoming);
    }

    /// <summary>Ends an overlap: the old song stops, the new one plays at full volume. Call under _gate.</summary>
    private void StopFade()
    {
        _incomingGain = 1;
        if (_fading is null) return;
        var fading = _fading;
        _fading = null;
        fading.Playbin.SetState(Gst.State.Null); // silent now; the rest can wait for the main loop
        GLib.Functions.IdleAdd(GLib.Constants.PRIORITY_DEFAULT, () =>
        {
            fading.Dispose();
            return false;
        });
        _main.SetVolume(_volume);
        UpdateFadeTimer();
    }

    private void OnBusMessage(Pipeline pipeline, Gst.Message message)
    {
        long source;
        lock (_gate)
        {
            if (_disposed) return;
            if (pipeline == _fading)
            {
                // The old song of an overlap ended or broke: it is just dropped (Ended was raised at the start).
                if (message.Type.HasFlag(Gst.MessageType.Eos) || message.Type.HasFlag(Gst.MessageType.Error)) StopFade();
                return;
            }
            if (pipeline != _main) return;
            source = _source;
        }
        if (message.Type.HasFlag(Gst.MessageType.AsyncDone))
        {
            lock (_gate)
            {
                if (!_hasFile || _source != source) return;
                _prerolled = true;
                if (_pendingSeek.TakeWhenSeekable(canSeek: true) is { } held)
                {
                    _main.Playbin.SeekSimple(Gst.Format.Time, Gst.SeekFlags.Flush | Gst.SeekFlags.Accurate, held.Ticks * 100);
                    _lastPosition = held;
                }
            }
        }
        else if (message.Type.HasFlag(Gst.MessageType.StreamStart))
        {
            OnStreamStart(pipeline);
        }
        else if (message.Type.HasFlag(Gst.MessageType.Eos))
        {
            // playbin stays PLAYING after the end, so a rewind would play again: stop at the end like
            // Windows' MediaPlayer does. Repeat One seeks and plays explicitly.
            lock (_gate)
            {
                if (_hasFile && pipeline == _main)
                {
                    _main.Playbin.SetState(Gst.State.Paused);
                    _playing = false;
                    UpdateFadeTimer();
                }
            }
            Ended?.Invoke(this, new AudioSourceEventArgs(source));
        }
        else if (message.Type.HasFlag(Gst.MessageType.Error))
        {
            var text = ParseError(message);
            lock (_gate)
            {
                if (_source != source || pipeline != _main) return; // a file opened meanwhile replaced the one that failed
                _main.Playbin.SetState(Gst.State.Null);
                _hasFile = false;
                _playing = false;
                UpdateFadeTimer();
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

    [LibraryImport("libgobject-2.0.so.0", StringMarshalling = StringMarshalling.Utf8)]
    private static partial ulong g_signal_connect_data(IntPtr instance, string signal, IntPtr handler, IntPtr data, IntPtr destroy, int flags);

    [LibraryImport("libgobject-2.0.so.0")]
    private static partial void g_signal_handler_disconnect(IntPtr instance, ulong id);

    [LibraryImport("libgobject-2.0.so.0", StringMarshalling = StringMarshalling.Utf8)]
    private static partial void g_object_set_property(IntPtr instance, string name, IntPtr value);

    public void Dispose()
    {
        lock (_gate)
        {
            if (_disposed) return;
            _disposed = true;
            _hasFile = false;
            lock (_nextGate) _closed = true;
            _fadeTimer.Dispose();
            _fading?.Dispose();
            _fading = null;
            _main.Dispose();
        }
        if (_self.IsAllocated) _self.Free();
    }
}
