using System.Text.RegularExpressions;

namespace MusicApp.Core.Sync;

/// <summary>
/// Limits and constants both ends of the sync protocol agree on. A port of
/// <c>syncprotocol/.../Protocol.kt</c>: the phone runs the Kotlin version, so these must not drift.
/// </summary>
public static class SyncProtocol
{
    /// <summary>What a hub reports in <see cref="HubInfo.Protocol"/> (2 adds the theme_mode and discord_presence prefs).</summary>
    public const int Version = 2;

    /// <summary>The oldest protocol this build still syncs with.</summary>
    public const int MinCompatibleVersion = 1;

    /// <summary>The <c>v=</c> of a pairing link; moves only when the link itself changes shape.</summary>
    public const int PairingLinkVersion = 1;

    public const long MaxBlobBytes = 512L * 1024 * 1024;
    public const long MaxChangesBodyBytes = 5L * 1024 * 1024;
    public const int MaxRecordsPerPush = 200;
    public const int MaxRecordsPerPull = 500;

    /// <summary>The hub never trusts a device clock further ahead than this.</summary>
    public const long MaxFutureSkewMs = 5L * 60 * 1000;

    /// <summary>A pairing code stops working after this long.</summary>
    public const long PairingTokenTtlMs = 10L * 60 * 1000;

    public const int MaxPairingAddresses = 4;
}

public static class HubKind
{
    /// <summary>A PC running the app and hosting sync for the user's other devices.</summary>
    public const string Pc = "pc";

    /// <summary>The standalone headless relay on a server or VM.</summary>
    public const string Relay = "relay";

    public static bool IsValid(string kind) => kind is Pc or Relay;
}

public static class PushStatus
{
    public const string Accepted = "accepted";

    /// <summary>Another device's newer version already won; <see cref="PushResult.Winner"/> carries it.</summary>
    public const string Superseded = "superseded";
}

public static class RecordTypes
{
    public const string Song = "song";
    public const string Playlist = "playlist";
    public const string PlaylistItem = "playlist_item";
    public const string Label = "label";
    public const string SongLabel = "song_label";
    public const string ChatSession = "chat_session";
    public const string ChatMessage = "chat_message";
    public const string Pref = "pref";

    public static readonly IReadOnlySet<string> All = new HashSet<string>(StringComparer.Ordinal)
        { Song, Playlist, PlaylistItem, Label, SongLabel, ChatSession, ChatMessage, Pref };
}

/// <summary>Keys made of several parts (a playlist entry is playlist + song) join them with U+001F.</summary>
public static class RecordKeys
{
    private const char Separator = '\u001F';

    /// <summary>"Liked Songs" is a normal playlist locally but must be the same record on every device.</summary>
    public const string LikedPlaylist = "system:liked";

    public static string Join(params string[] parts)
    {
        if (parts.Length == 0) throw new ArgumentException("A key needs at least one part", nameof(parts));
        if (parts.Any(p => p.Contains(Separator, StringComparison.Ordinal)))
            throw new ArgumentException("A key part must not contain the separator character", nameof(parts));
        return string.Join(Separator, parts);
    }

    public static string[] Split(string key) => key.Split(Separator);
}

/// <summary>Audio files are stored as <c>&lt;videoId&gt;.&lt;ext&gt;</c>; names come off the network, so they are validated hard.</summary>
public static partial class BlobNames
{
    [GeneratedRegex(@"\A[A-Za-z0-9_-]{6,32}\z")]
    private static partial Regex VideoId();

    [GeneratedRegex(@"\A[a-z0-9]{2,5}\z")]
    private static partial Regex Extension();

    [GeneratedRegex(@"\A[0-9a-f]{64}\z")]
    private static partial Regex Sha256();

    public static string Of(string videoId, string ext)
    {
        if (!VideoId().IsMatch(videoId)) throw new ArgumentException("Invalid video id", nameof(videoId));
        if (!Extension().IsMatch(ext)) throw new ArgumentException("Invalid extension", nameof(ext));
        return videoId + "." + ext;
    }

    /// <summary>Splits a blob name into (videoId, extension), or null when it is anything but a plain safe name.</summary>
    public static (string VideoId, string Ext)? Parse(string name)
    {
        var dot = name.LastIndexOf('.');
        if (dot <= 0) return null;
        var videoId = name[..dot];
        var ext = name[(dot + 1)..];
        return VideoId().IsMatch(videoId) && Extension().IsMatch(ext) ? (videoId, ext) : null;
    }

    public static bool IsValidSha256(string value) => Sha256().IsMatch(value);
}
