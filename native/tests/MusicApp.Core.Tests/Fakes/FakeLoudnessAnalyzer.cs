using MusicApp.Core.Playback;

namespace MusicApp.Core.Tests.Fakes;

/// <summary>Per-file ReplayGain values set by the test; counts lookups.</summary>
public sealed class FakeLoudnessAnalyzer : ILoudnessAnalyzer
{
    public Dictionary<string, double?> GainDb { get; } = [];
    public HashSet<string> Throws { get; } = [];
    public int Calls;

    public double? TrackGainDb(string filePath)
    {
        Interlocked.Increment(ref Calls);
        if (Throws.Contains(filePath)) throw new IOException("unreadable");
        return GainDb.TryGetValue(filePath, out var g) ? g : null;
    }
}
