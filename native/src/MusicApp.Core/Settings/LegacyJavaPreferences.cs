using System.Globalization;
using System.Xml;
using System.Xml.Linq;
using MusicApp.Core.Platform;

namespace MusicApp.Core.Settings;

/// <summary>
/// Reads what the old PC app kept in Java preferences (DesktopKeyValueStore: node
/// <c>com/crazyman28/musicapp</c> of <c>Preferences.userRoot()</c>). On Linux that is
/// <c>~/.java/.userPrefs/com/crazyman28/musicapp/prefs.xml</c>; on Windows the registry key
/// <c>HKCU\Software\JavaSoft\Prefs\com\crazyman28\musicapp</c>. Never writes.
/// </summary>
public static class LegacyJavaPreferences
{
    public const string LikedPlaylistKey = "liked_playlist_id";

    /// <summary>AppPreferences.likedPlaylistId: the stored id when it is &gt; 0, else null.</summary>
    public static long? ReadLikedPlaylistId(OsKind os, string home)
    {
        var raw = os == OsKind.Windows ? ReadWindows(LikedPlaylistKey) : ReadLinux(home, LikedPlaylistKey);
        return long.TryParse(raw, NumberStyles.Integer, CultureInfo.InvariantCulture, out var id) && id > 0 ? id : null;
    }

    /// <summary>A string preference, or null when unset or unreadable.</summary>
    public static string? ReadString(OsKind os, string home, string key) => throw new NotImplementedException();

    /// <summary>Undoes java.util.prefs.WindowsPreferences' value escaping ("/O/N_/D/E/V/I/C/E" is "ON_DEVICE").</summary>
    public static string DecodeWindowsValue(string stored) => throw new NotImplementedException();

    private static string? ReadLinux(string home, string key)
    {
        var file = Path.Combine(home, ".java", ".userPrefs", "com", "crazyman28", "musicapp", "prefs.xml");
        if (!File.Exists(file)) return null;
        try
        {
            var settings = new XmlReaderSettings { DtdProcessing = DtdProcessing.Ignore, XmlResolver = null };
            using var reader = XmlReader.Create(file, settings);
            return XDocument.Load(reader).Root?.Elements("entry")
                .FirstOrDefault(e => (string?)e.Attribute("key") == key)?.Attribute("value")?.Value;
        }
        catch (Exception e) when (e is XmlException or IOException or UnauthorizedAccessException)
        {
            return null;
        }
    }

    private static string? ReadWindows(string key)
    {
        if (!OperatingSystem.IsWindows()) return null;
        try
        {
            // java.util.prefs.WindowsPreferences escapes upper-case letters and '/'; this key has neither.
            using var node = Microsoft.Win32.Registry.CurrentUser.OpenSubKey(@"Software\JavaSoft\Prefs\com\crazyman28\musicapp");
            return node?.GetValue(key) as string;
        }
        catch (Exception e) when (e is System.Security.SecurityException or IOException or UnauthorizedAccessException)
        {
            return null;
        }
    }
}
