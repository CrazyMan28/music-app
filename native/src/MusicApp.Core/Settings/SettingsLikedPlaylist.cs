using MusicApp.Core.Library;

namespace MusicApp.Core.Settings;

/// <summary>Keeps the "Liked Songs" id in <see cref="AppSettings.LikedPlaylistId"/>, importing the old app's id once.</summary>
public sealed class SettingsLikedPlaylist : ILikedPlaylistPreference
{
    public SettingsLikedPlaylist(ISettingsStore settings, Func<long?> legacyId) => throw new NotImplementedException();

    public long? LikedPlaylistId { get => throw new NotImplementedException(); set => throw new NotImplementedException(); }
}
