using MusicApp.Core.Library;

namespace MusicApp.Core.Settings;

/// <summary>
/// Keeps the "Liked Songs" id in <see cref="AppSettings.LikedPlaylistId"/>. The first time (no id
/// saved yet) it takes the old app's id from <paramref name="legacyId"/>, e.g.
/// <see cref="LegacyJavaPreferences.ReadLikedPlaylistId"/>. The library sets the id while it writes,
/// so a settings file that cannot be saved never fails a library change: the id is then kept in
/// memory for this session and the reason is in <see cref="Problem"/>.
/// </summary>
public sealed class SettingsLikedPlaylist : ILikedPlaylistPreference
{
    private readonly ISettingsStore _settings;
    private readonly Lock _lock = new();
    private bool _unsaved;
    private long? _unsavedId;

    public SettingsLikedPlaylist(ISettingsStore settings, Func<long?> legacyId)
    {
        _settings = settings;
        if (settings.Current.LikedPlaylistId == null && legacyId() is { } old)
            Save(old, s => s.LikedPlaylistId == null ? s with { LikedPlaylistId = old } : s);
    }

    /// <summary>Why the id could not be saved; null when all is well.</summary>
    public string? Problem { get; private set; }

    public long? LikedPlaylistId
    {
        get { lock (_lock) return _unsaved ? _unsavedId : _settings.Current.LikedPlaylistId; }
        set => Save(value, s => s with { LikedPlaylistId = value });
    }

    private void Save(long? value, Func<AppSettings, AppSettings> change)
    {
        lock (_lock)
        {
            try
            {
                _settings.Update(change);
                _unsaved = false;
            }
            catch (Exception e) when (e is IOException or UnauthorizedAccessException)
            {
                _unsaved = true;
                _unsavedId = value;
                Problem = $"The Liked Songs playlist could not be saved in the settings ({e.Message}).";
            }
        }
    }
}
