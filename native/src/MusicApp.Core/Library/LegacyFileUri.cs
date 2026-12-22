using MusicApp.Core.Platform;

namespace MusicApp.Core.Library;

/// <summary>
/// <c>songs.localUri</c> as the old PC app wrote it: Java's <c>File.toURI().toString()</c>
/// (e.g. <c>file:/C:/Users/me/a%20b.m4a</c>). New rows are written the same way; plain paths are read too.
/// </summary>
public static class LegacyFileUri
{
    public static string FromPath(string path, OsKind? os = null) => throw new NotImplementedException();

    public static string ToPath(string stored, OsKind? os = null) => throw new NotImplementedException();
}
