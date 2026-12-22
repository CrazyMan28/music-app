namespace MusicApp.Core.Settings;

/// <summary>User settings of the native PC apps, stored as JSON in <see cref="Platform.AppPaths.SettingsFile"/>.</summary>
public sealed record AppSettings
{
    public ThemeChoice Theme { get; init; } = ThemeChoice.System;
    public bool ShareOnDiscord { get; init; }
    public bool PauseWhenOtherAppPlays { get; init; } = true;
    public bool CloseToTray { get; init; }
    public double Volume { get; init; } = 0.8;
    public bool Shuffle { get; init; }
    public Playback.RepeatMode Repeat { get; init; } = Playback.RepeatMode.Off;

    /// <summary>Plays every song at a similar loudness, using its ReplayGain tags when it has them.</summary>
    public bool NormalizeVolume { get; init; } = true;

    /// <summary>On start, the last queue is loaded paused where it was.</summary>
    public bool ResumePlaybackOnStart { get; init; } = true;

    /// <summary>Pause when headphones are unplugged, Bluetooth disconnects or the output in use goes away.</summary>
    public bool PauseWhenHeadphonesUnplugged { get; init; } = true;

    /// <summary>Play on when the headphones come back within <see cref="ResumeWhenHeadphonesReconnectSeconds"/>, if unplugging paused it.</summary>
    public bool ResumeWhenHeadphonesReconnect { get; init; }

    public int ResumeWhenHeadphonesReconnectSeconds { get; init; } = 30;

    /// <summary>Seconds the end of a song overlaps the next (0 = off, at most 12). Needs an output that can play two files at once.</summary>
    public int CrossfadeSeconds { get; init; } = 1;

    /// <summary>Id of the "Liked Songs" playlist (the old app kept it in Java preferences as <c>liked_playlist_id</c>).</summary>
    public long? LikedPlaylistId { get; init; }
}

public enum ThemeChoice { System, Light, Dark }

public interface ISettingsStore
{
    event EventHandler<AppSettings>? Changed;
    AppSettings Current { get; }
    /// <summary>Applies <paramref name="change"/> and saves atomically (write temp file, then replace).</summary>
    void Update(Func<AppSettings, AppSettings> change);
}

/// <summary>API keys and tokens: DPAPI (current user) on Windows, an owner-only (0600) file on Linux. Never synced.</summary>
public interface ISecretStore
{
    string? Get(string name);
    void Set(string name, string? value);
}
