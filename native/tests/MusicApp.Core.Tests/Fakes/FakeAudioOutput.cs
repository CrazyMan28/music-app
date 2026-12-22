using MusicApp.Core.Playback;

namespace MusicApp.Core.Tests.Fakes;

/// <summary>An audio engine that plays nothing and records what it was told.</summary>
public sealed class FakeAudioOutput : IAudioOutput
{
    private readonly Lock _gate = new();
    private readonly List<string> _calls = [];

    public event EventHandler? Ended;
    public event EventHandler<string>? Failed;

    public string? OpenFile { get; private set; }
    public bool Playing { get; private set; }
    public TimeSpan Position { get; set; }
    public TimeSpan Duration { get; set; } = TimeSpan.FromMinutes(3);
    public double Volume { get; set; } = 1.0;
    public bool Disposed { get; private set; }
    /// <summary>Files whose Open throws, like a missing file.</summary>
    public HashSet<string> Broken { get; } = [];

    public IReadOnlyList<string> Calls { get { lock (_gate) return _calls.ToList(); } }
    public IReadOnlyList<string> Opened { get { lock (_gate) return _calls.Where(c => c.StartsWith("open:")).Select(c => c[5..]).ToList(); } }
    public void ClearCalls() { lock (_gate) _calls.Clear(); }

    private void Record(string call) { lock (_gate) _calls.Add(call); }

    public void Open(string filePath)
    {
        Record("open:" + filePath);
        OpenFile = null;
        Playing = false;
        if (Broken.Contains(filePath)) throw new FileNotFoundException("Downloaded audio file is missing.", filePath);
        OpenFile = filePath;
        Position = TimeSpan.Zero;
        Playing = false;
    }

    /// <summary>With nothing open (never opened, or after a failure) Play does nothing, like playbin.</summary>
    public void Play() { Record("play"); if (OpenFile is not null) Playing = true; }
    public void Pause() { Record("pause"); Playing = false; }
    public void Seek(TimeSpan position) { Record("seek:" + position.TotalSeconds); Position = position; }

    /// <summary>The file played to its end. Like GStreamer's playbin after EOS, the output is still "playing":
    /// a seek would start the sound again unless the controller pauses it.</summary>
    public void RaiseEnded() => Ended?.Invoke(this, EventArgs.Empty);
    /// <summary>The engine gave up on the file: like GstAudioOutput, nothing is open afterwards.</summary>
    public void RaiseFailed(string message) { Playing = false; OpenFile = null; Failed?.Invoke(this, message); }
    public bool HasListeners => Ended is not null || Failed is not null;

    public void Dispose() => Disposed = true;
}
