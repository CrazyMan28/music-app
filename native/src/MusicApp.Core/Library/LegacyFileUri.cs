using System.Globalization;
using System.Text;
using MusicApp.Core.Platform;

namespace MusicApp.Core.Library;

/// <summary>
/// <c>songs.localUri</c> as the old PC app wrote it: Java's <c>File.toURI().toString()</c>
/// (DesktopDownloadRepository, LocalLibraryImporter and the sync RecordApplier all do this), e.g.
/// <c>file:/C:/Users/me/a%20b.m4a</c> or <c>file:/home/me/a%20b.m4a</c>. New rows are written the same
/// way so the old app and the sync engine keep reading them; plain paths and other <c>file:</c>
/// spellings are read too.
/// </summary>
public static class LegacyFileUri
{
    private static OsKind CurrentOs => OperatingSystem.IsWindows() ? OsKind.Windows : OsKind.Linux;

    /// <summary>The URI Java's <c>new File(path).toURI().toString()</c> gives for an absolute file path.</summary>
    public static string FromPath(string path, OsKind? os = null)
    {
        var p = (os ?? CurrentOs) == OsKind.Windows ? path.Replace('\\', '/') : path;
        // java.io.File.toURI: slashify, then UNC paths get two more slashes.
        if (!p.StartsWith('/')) p = "/" + p;
        if (p.StartsWith("//", StringComparison.Ordinal)) p = "//" + p;

        var sb = new StringBuilder("file:", p.Length + 16);
        for (var i = 0; i < p.Length; i++)
        {
            var c = p[i];
            if (c < 0x80)
            {
                if (IsJavaPathChar(c)) sb.Append(c);
                else AppendEscaped(sb, c.ToString());
            }
            else if (char.IsHighSurrogate(c) && i + 1 < p.Length && char.IsLowSurrogate(p[i + 1]))
            {
                sb.Append(c).Append(p[++i]); // java.net.URI keeps "other" characters as they are
            }
            else if (char.IsWhiteSpace(c) || char.IsControl(c) || char.IsSurrogate(c))
            {
                AppendEscaped(sb, c.ToString());
            }
            else
            {
                sb.Append(c);
            }
        }
        return sb.ToString();
    }

    /// <summary>The local path a stored <c>localUri</c> points at. Values that are not <c>file:</c> URIs are returned unchanged.</summary>
    public static string ToPath(string stored, OsKind? os = null)
    {
        var windows = (os ?? CurrentOs) == OsKind.Windows;
        if (!stored.StartsWith("file:", StringComparison.OrdinalIgnoreCase)) return stored;

        var rest = PercentDecode(stored["file:".Length..]);
        string path;
        if (rest.StartsWith("////", StringComparison.Ordinal))
        {
            path = "//" + rest[4..]; // UNC, as java.io.File writes it
        }
        else if (rest.StartsWith("///", StringComparison.Ordinal))
        {
            path = rest[2..];
        }
        else if (rest.StartsWith("//", StringComparison.Ordinal))
        {
            var slash = rest.IndexOf('/', 2);
            var host = slash < 0 ? rest[2..] : rest[2..slash];
            var tail = slash < 0 ? "/" : rest[slash..];
            path = host.Length == 0 || host.Equals("localhost", StringComparison.OrdinalIgnoreCase) ? tail : "//" + host + tail;
        }
        else
        {
            path = rest;
        }

        if (!windows) return path;
        if (path.Length >= 3 && path[0] == '/' && char.IsAsciiLetter(path[1]) && path[2] == ':') path = path[1..];
        return path.Replace('/', '\\');
    }

    // java.net.URI L_PATH: unreserved, escaped, ":@&=+$," and ";/".
    private static bool IsJavaPathChar(char c) =>
        char.IsAsciiLetterOrDigit(c) || "_-!.~'()*:@&=+$,;/".Contains(c);

    private static void AppendEscaped(StringBuilder sb, string s)
    {
        foreach (var b in Encoding.UTF8.GetBytes(s)) sb.Append('%').Append(b.ToString("X2", CultureInfo.InvariantCulture));
    }

    private static string PercentDecode(string s)
    {
        if (!s.Contains('%')) return s;
        var bytes = new List<byte>(s.Length);
        for (var i = 0; i < s.Length; i++)
        {
            if (s[i] == '%' && i + 2 < s.Length && Uri.IsHexDigit(s[i + 1]) && Uri.IsHexDigit(s[i + 2]))
            {
                bytes.Add(Convert.ToByte(s.Substring(i + 1, 2), 16));
                i += 2;
            }
            else if (char.IsHighSurrogate(s[i]) && i + 1 < s.Length && char.IsLowSurrogate(s[i + 1]))
            {
                bytes.AddRange(Encoding.UTF8.GetBytes(s.Substring(i++, 2)));
            }
            else
            {
                bytes.AddRange(Encoding.UTF8.GetBytes(s[i].ToString()));
            }
        }
        return Encoding.UTF8.GetString(bytes.ToArray());
    }
}
