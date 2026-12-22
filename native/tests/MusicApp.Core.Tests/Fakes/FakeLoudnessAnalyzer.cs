using MusicApp.Core.Playback;

namespace MusicApp.Core.Tests.Fakes;

/// <summary>Per-file ReplayGain values set by the test; counts lookups.</summary>
public sealed class FakeLoudnessAnalyzer : ILoudnessAnalyzer
{
    public Dictionary<string, double?> GainDb { get; } = [];
    public HashSet<string> Throws { get; } = [];
    /// <summary>What a file in <see cref="Throws"/> throws (TagLib can throw nearly anything for a damaged file).</summary>
    public Func<Exception> ThrowWith { get; set; } = () => new IOException("unreadable");
    public int Calls;

    public double? TrackGainDb(string filePath)
    {
        Interlocked.Increment(ref Calls);
        if (Throws.Contains(filePath)) throw ThrowWith();
        return GainDb.TryGetValue(filePath, out var g) ? g : null;
    }
}
