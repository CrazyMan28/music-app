using MusicApp.Core.Platform;

namespace MusicApp.Core.Settings;

/// <summary>Reads what the old PC app kept in Java preferences (node <c>com/crazyman28/musicapp</c>).</summary>
public static class LegacyJavaPreferences
{
    public static long? ReadLikedPlaylistId(OsKind os, string home) => throw new NotImplementedException();
}
