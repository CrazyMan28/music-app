namespace MusicApp.Core.Tests.Fakes;

public static class GgufBytes
{
    /// <summary>Makes test bytes look like a GGUF file (its first four bytes are the "GGUF" magic).</summary>
    public static byte[] Gguf(this byte[] bytes)
    {
        "GGUF"u8.CopyTo(bytes);
        return bytes;
    }
}
