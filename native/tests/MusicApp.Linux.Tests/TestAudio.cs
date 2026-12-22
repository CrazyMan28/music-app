namespace MusicApp.Linux.Tests;

/// <summary>Writes short audio files for tests: a sine tone as 16-bit mono PCM WAV.</summary>
public static class TestAudio
{
    public static string WriteTone(string path, double seconds, int sampleRate = 8000)
    {
        var samples = (int)(seconds * sampleRate);
        using var w = new BinaryWriter(File.Create(path));
        w.Write("RIFF"u8);
        w.Write(36 + samples * 2);
        w.Write("WAVEfmt "u8);
        w.Write(16);
        w.Write((short)1);          // PCM
        w.Write((short)1);          // mono
        w.Write(sampleRate);
        w.Write(sampleRate * 2);    // byte rate
        w.Write((short)2);          // block align
        w.Write((short)16);         // bits per sample
        w.Write("data"u8);
        w.Write(samples * 2);
        for (var i = 0; i < samples; i++)
            w.Write((short)(Math.Sin(2 * Math.PI * 440 * i / sampleRate) * 8000));
        return path;
    }
}
