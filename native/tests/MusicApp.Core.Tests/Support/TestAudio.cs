namespace MusicApp.Core.Tests.Support;

/// <summary>Tiny real audio files, for code that checks a file really plays (TagLib reads its duration).</summary>
public static class TestAudio
{
    /// <summary>Writes an 8 kHz, 8-bit mono PCM WAV of silence.</summary>
    public static void WriteSilentWav(string file, int seconds = 1)
    {
        const int rate = 8000;
        var data = rate * seconds;
        using var w = new BinaryWriter(File.Create(file));
        w.Write("RIFF"u8); w.Write(36 + data); w.Write("WAVE"u8);
        w.Write("fmt "u8); w.Write(16); w.Write((short)1); w.Write((short)1); w.Write(rate); w.Write(rate); w.Write((short)1); w.Write((short)8);
        w.Write("data"u8); w.Write(data); w.Write(new byte[data]);
    }
}
