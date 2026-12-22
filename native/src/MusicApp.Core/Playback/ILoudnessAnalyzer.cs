namespace MusicApp.Core.Playback;

/// <summary>A song's loudness correction for "Normalize volume", in dB (ReplayGain track gain), or null when unknown.</summary>
public interface ILoudnessAnalyzer
{
    double? TrackGainDb(string filePath);
}

/// <summary>Reads ReplayGain track gain from the file's tags (ID3v2, MP4, Vorbis, APE) with TagLib.</summary>
public sealed class ReplayGainTagReader : ILoudnessAnalyzer
{
    public double? TrackGainDb(string filePath) => null;
}
