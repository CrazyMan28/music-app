namespace MusicApp.Core.Playback;

/// <summary>A song's loudness correction for "Normalize volume", in dB (ReplayGain track gain), or null when unknown.</summary>
public interface ILoudnessAnalyzer
{
    double? TrackGainDb(string filePath);
}

/// <summary>Reads ReplayGain track gain from the file's tags (ID3v2, MP4, Vorbis, APE) with TagLib.</summary>
public sealed class ReplayGainTagReader : ILoudnessAnalyzer
{
    public double? TrackGainDb(string filePath)
    {
        try
        {
            using var file = TagLib.File.Create(filePath);
            var gain = file.Tag.ReplayGainTrackGain;
            return double.IsNaN(gain) || double.IsInfinity(gain) ? null : gain;
        }
#pragma warning disable CA1031 // TagLib throws nearly anything (IndexOutOfRange, NullReference, Overflow…) for a damaged file
        catch (Exception)
        {
            return null; // unreadable, damaged or no tags: played as it is
        }
#pragma warning restore CA1031
    }
}
