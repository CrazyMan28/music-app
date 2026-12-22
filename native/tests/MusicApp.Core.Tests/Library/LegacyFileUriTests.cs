using MusicApp.Core.Library;
using MusicApp.Core.Platform;

namespace MusicApp.Core.Tests.Library;

/// <summary>
/// The old PC app stores <c>songs.localUri</c> as Java's <c>File.toURI().toString()</c>
/// (DesktopDownloadRepository, LocalLibraryImporter, RecordApplier), e.g. <c>file:/C:/Users/me/a.m4a</c>.
/// </summary>
public class LegacyFileUriTests
{
    [Theory]
    [InlineData("/home/me/.local/share/musicapp/music/abc123.m4a", "file:/home/me/.local/share/musicapp/music/abc123.m4a")]
    [InlineData("/home/me/My Music/a b.webm", "file:/home/me/My%20Music/a%20b.webm")]
    [InlineData("/home/me/100%/x#1?.mp3", "file:/home/me/100%25/x%231%3F.mp3")]
    [InlineData("/home/me/keep:@&=+$,;!~*'()_-.mp3", "file:/home/me/keep:@&=+$,;!~*'()_-.mp3")]
    [InlineData("/home/me/[x]{y}\"<>^`|.mp3", "file:/home/me/%5Bx%5D%7By%7D%22%3C%3E%5E%60%7C.mp3")]
    [InlineData("/home/me/Müsik/日本.mp3", "file:/home/me/Müsik/日本.mp3")]
    public void Linux_paths_become_the_same_uri_as_java(string path, string uri)
    {
        Assert.Equal(uri, LegacyFileUri.FromPath(path, OsKind.Linux));
        Assert.Equal(path, LegacyFileUri.ToPath(uri, OsKind.Linux));
    }

    [Theory]
    [InlineData(@"C:\Users\me\AppData\Local\MusicApp\music\abc123.m4a", "file:/C:/Users/me/AppData/Local/MusicApp/music/abc123.m4a")]
    [InlineData(@"C:\Users\Jane Doe\music\a.m4a", "file:/C:/Users/Jane%20Doe/music/a.m4a")]
    [InlineData(@"\\server\share\music\a.m4a", "file:////server/share/music/a.m4a")]
    public void Windows_paths_become_the_same_uri_as_java(string path, string uri)
    {
        Assert.Equal(uri, LegacyFileUri.FromPath(path, OsKind.Windows));
        Assert.Equal(path, LegacyFileUri.ToPath(uri, OsKind.Windows));
    }

    [Theory]
    [InlineData("file:///C:/Users/me/a%20b.m4a", @"C:\Users\me\a b.m4a")]
    [InlineData("file://localhost/C:/x.m4a", @"C:\x.m4a")]
    [InlineData("file://server/share/x.m4a", @"\\server\share\x.m4a")]
    [InlineData("FILE:/C:/x.m4a", @"C:\x.m4a")]
    [InlineData(@"C:\plain\path.m4a", @"C:\plain\path.m4a")]
    public void Windows_reads_other_uri_spellings_and_plain_paths(string stored, string path) =>
        Assert.Equal(path, LegacyFileUri.ToPath(stored, OsKind.Windows));

    [Theory]
    [InlineData("file:///home/me/a%20b.m4a", "/home/me/a b.m4a")]
    [InlineData("/home/me/plain.m4a", "/home/me/plain.m4a")]
    [InlineData("/home/me/100%.m4a", "/home/me/100%.m4a")]
    public void Linux_reads_other_uri_spellings_and_plain_paths(string stored, string path) =>
        Assert.Equal(path, LegacyFileUri.ToPath(stored, OsKind.Linux));
}
