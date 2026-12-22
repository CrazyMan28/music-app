using MusicApp.Core.Playback;

namespace MusicApp.Core.Tests.Fakes;

/// <summary>An audio engine that plays nothing and records what it was told.</summary>
public sealed class FakeAudioOutput : IAudioOutput
{
    private readonly Lock _gate = new();
    private readonly List<string> _calls = [];

    public event EventHandler<AudioSourceEventArgs>? Ended;
    public event EventHandler<AudioFailedEventArgs>? Failed;

    public string? OpenFile { get; private set; }
    /// <summary>The number the last <see cref="Open"/> returned.</summary>
    public long Source { get; private set; }
    public bool Playing { get; private set; }
    public TimeSpan Position { get; set; }
    public TimeSpan Duration { get; set; } = TimeSpan.FromMinutes(3);
    public double Volume { get; set; } = 1.0;
    public bool Disposed { get; private set; }
    /// <summary>Files whose Open throws, like a missing file.</summary>
    public HashSet<string> Broken { get; } = [];
    /// <summary>Like Windows' MediaPlayer before MediaOpened: a Seek before <see cref="FinishOpening"/> is ignored.</summary>
    public bool SeekNeedsOpened { get; set; }
    private bool _opened = true;
    /// <summary>The engine has read the file (MediaOpened); seeks work from now on.</summary>
    public void FinishOpening() => _opened = true;

    public IReadOnlyList<string> Calls { get { lock (_gate) return _calls.ToList(); } }
    public IReadOnlyList<string> Opened { get { lock (_gate) return _calls.Where(c => c.StartsWith("open:")).Select(c => c[5..]).ToList(); } }
    public void ClearCalls() { lock (_gate) _calls.Clear(); }

    private void Record(string call) { lock (_gate) _calls.Add(call); }

    public long Open(string filePath)
    {
        Record("open:" + filePath);
        Source++;
        OpenFile = null;
        Playing = false;
        if (Broken.Contains(filePath)) throw new FileNotFoundException("Downloaded audio file is missing.", filePath);
        OpenFile = filePath;
        _opened = !SeekNeedsOpened;
        Position = TimeSpan.Zero;
        Playing = false;
        return Source;
    }

    /// <summary>With nothing open (never opened, or after a failure) Play does nothing, like playbin.</summary>
    public void Play() { Record("play"); if (OpenFile is not null) Playing = true; }
    public void Pause() { Record("pause"); Playing = false; }
    public void Seek(TimeSpan position) { Record("seek:" + position.TotalSeconds); if (_opened) Position = position; }

    /// <summary>The file played to its end. Like GStreamer's playbin after EOS, the output is still "playing":
    /// a seek would start the sound again unless the controller pauses it.</summary>
    public void RaiseEnded() => RaiseEnded(Source);
    /// <summary>An end-of-file for <paramref name="source"/>, e.g. one that arrives late, after the next Open.</summary>
    public void RaiseEnded(long source) => Ended?.Invoke(this, new AudioSourceEventArgs(source));
    /// <summary>The engine gave up on the file: like GstAudioOutput, nothing is open afterwards.</summary>
    public void RaiseFailed(string message) { Playing = false; OpenFile = null; Failed?.Invoke(this, new AudioFailedEventArgs(Source, message)); }
    /// <summary>A failure report for <paramref name="source"/> that arrives late, after the next Open (the current file is fine).</summary>
    public void RaiseFailed(long source, string message) => Failed?.Invoke(this, new AudioFailedEventArgs(source, message));
    public bool HasListeners => Ended is not null || Failed is not null;

    public void Dispose() => Disposed = true;
}
