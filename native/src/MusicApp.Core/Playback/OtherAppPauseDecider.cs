namespace MusicApp.Core.Playback;

/// <summary>One audio session of the default output device, as the OS reports it (WASAPI on Windows).</summary>
/// <param name="IsAudible">Active and actually making sound (peak above silence). Report the Windows system-sounds session as not audible.</param>
public sealed record AudioSessionSnapshot(string Id, int ProcessId, string ProcessName, bool IsAudible);

/// <summary>
/// Decides when MusicApp should pause because another app started playing sound, what Android audio focus
/// does for YouTube Music, done by hand on a PC. Ported from the old app's <c>OtherAudioPauseDecider</c> and
/// the baseline rules of <c>OtherAudioPauseController</c> (desktopApp/src/main/.../desktop/media/).
/// The app polls the audio sessions every ~250 ms and calls <see cref="ShouldPause"/> with each sample.
/// <list type="bullet">
/// <item>Another app must be audible for <see cref="DefaultSustain"/> before it counts, so notification dings,
/// a UI click or a short preview never stop the music.</item>
/// <item>Silences shorter than <see cref="DefaultQuietGap"/> keep one burst; a burst pauses us at most once.</item>
/// <item>Only an app that was not already playing when our playback started pauses us. If the user presses
/// play over another app, MusicApp is the newcomer and wins for that whole stretch of playback, even across
/// the other app's pauses. Once we pause or stop, every app is a candidate again.</item>
/// <item>What is audible on the first sample after the setting is turned on (or the app starts), and in the
/// <see cref="DeviceSettle"/> after <see cref="OutputDeviceChanged"/>, was already playing.</item>
/// <item>Our own process never counts. All sessions of one process are one source.</item>
/// </list>
/// Thread-safe.
/// </summary>
public sealed class OtherAppPauseDecider
{
    public static readonly TimeSpan DefaultSustain = TimeSpan.FromSeconds(1);
    public static readonly TimeSpan DefaultQuietGap = TimeSpan.FromMilliseconds(600);

    /// <summary>After a device switch apps reopen their streams on the new device one by one for about this long.</summary>
    public static readonly TimeSpan DeviceSettle = TimeSpan.FromSeconds(2);

    private readonly int _ownProcessId;
    private readonly TimeProvider _time;
    private readonly long _sustainMs;
    private readonly long _quietGapMs;
    private readonly Lock _gate = new();

    private readonly Dictionary<string, Burst> _bursts = [];
    /// <summary>Sources that were there before the current stretch of our playback; they never pause us.</summary>
    private readonly HashSet<string> _present = [];
    /// <summary>When the current stretch of our playback began; null while paused.</summary>
    private long? _ownPlayingSince;
    /// <summary>True until the first sample after the setting was (re)enabled.</summary>
    private bool _needsBaseline = true;
    private long? _deviceChangedAtMs;

    private sealed class Burst(long startMs)
    {
        public long StartMs { get; } = startMs;
        public long LastActiveMs { get; set; } = startMs;
        public bool Paused { get; set; }
    }

    public OtherAppPauseDecider(int ownProcessId) : this(ownProcessId, TimeProvider.System) { }

    /// <param name="time">The clock (tests pass a fake one).</param>
    public OtherAppPauseDecider(int ownProcessId, TimeProvider time, TimeSpan? sustain = null, TimeSpan? quietGap = null)
    {
        _ownProcessId = ownProcessId;
        _time = time;
        _sustainMs = (long)(sustain ?? DefaultSustain).TotalMilliseconds;
        _quietGapMs = (long)(quietGap ?? DefaultQuietGap).TotalMilliseconds;
    }

    /// <summary>One sample of the output device's sessions. Returns true when the player should pause now.</summary>
    /// <param name="weArePlaying">Whether MusicApp itself is playing right now.</param>
    /// <param name="enabled">The "Pause when another app plays sound" setting.</param>
    public bool ShouldPause(IReadOnlyCollection<AudioSessionSnapshot> sessions, bool weArePlaying, bool enabled)
    {
        lock (_gate)
        {
            var now = NowMs();
            if (!enabled)
            {
                OnOwnPlayback(false, now);
                _needsBaseline = true;
                return false;
            }

            OnOwnPlayback(weArePlaying, now);
            var sources = sessions
                .Where(s => s.ProcessId != _ownProcessId)
                .GroupBy(s => s.ProcessId > 0 ? $"pid:{s.ProcessId}" : $"session:{s.Id}")
                .Select(g => (Key: g.Key, Audible: g.Any(s => s.IsAudible)))
                .ToList();

            var settling = _deviceChangedAtMs is { } changed && now - changed < (long)DeviceSettle.TotalMilliseconds;
            if (_needsBaseline || settling)
            {
                _needsBaseline = false;
                foreach (var source in sources.Where(s => s.Audible)) _present.Add(source.Key);
            }

            var pause = false;
            foreach (var (key, audible) in sources)
            {
                if (OnSample(key, audible, now)) pause = true;
            }
            return pause;
        }
    }

    /// <summary>
    /// The default output device changed (headphones plugged in, a Bluetooth headset connected): every app
    /// that was playing reappears on the new device, so for <see cref="DeviceSettle"/> what is audible was
    /// already playing rather than new.
    /// </summary>
    public void OutputDeviceChanged()
    {
        lock (_gate) _deviceChangedAtMs = NowMs();
    }

    private long NowMs() => _time.GetUtcNow().ToUnixTimeMilliseconds();

    private void OnOwnPlayback(bool isPlaying, long nowMs)
    {
        if (isPlaying && _ownPlayingSince is null)
        {
            _ownPlayingSince = nowMs;
            // Whatever is still inside a burst right now was here first.
            _present.Clear();
            foreach (var (source, burst) in _bursts)
            {
                if (nowMs - burst.LastActiveMs < _quietGapMs) _present.Add(source);
            }
        }
        if (!isPlaying && _ownPlayingSince is not null)
        {
            _ownPlayingSince = null;
            _present.Clear();
        }
    }

    private bool OnSample(string source, bool active, long nowMs)
    {
        if (!active) return false;
        if (!_bursts.TryGetValue(source, out var burst) || nowMs - burst.LastActiveMs >= _quietGapMs)
        {
            burst = new Burst(nowMs);
            _bursts[source] = burst;
        }
        burst.LastActiveMs = nowMs;

        if (_ownPlayingSince is not { } ownStart) return false;
        if (_present.Contains(source) || burst.Paused || burst.StartMs < ownStart || nowMs - burst.StartMs < _sustainMs) return false;
        burst.Paused = true;
        return true;
    }
}
