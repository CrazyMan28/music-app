using MusicApp.Core.Library;

namespace MusicApp.Core.Settings;

/// <summary>
/// Keeps the "Liked Songs" id in <see cref="AppSettings.LikedPlaylistId"/>. The first time (no id
/// saved yet) it takes the old app's id from <paramref name="legacyId"/>, e.g.
/// <see cref="LegacyJavaPreferences.ReadLikedPlaylistId"/>.
/// </summary>
public sealed class SettingsLikedPlaylist : ILikedPlaylistPreference
{
    private readonly ISettingsStore _settings;

    public SettingsLikedPlaylist(ISettingsStore settings, Func<long?> legacyId)
    {
        _settings = settings;
        if (settings.Current.LikedPlaylistId == null && legacyId() is { } old)
            settings.Update(s => s.LikedPlaylistId == null ? s with { LikedPlaylistId = old } : s);
    }

    public long? LikedPlaylistId
    {
        get => _settings.Current.LikedPlaylistId;
        set => _settings.Update(s => s with { LikedPlaylistId = value });
    }
}
