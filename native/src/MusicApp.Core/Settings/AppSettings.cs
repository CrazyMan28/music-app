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
    public int CrossfadeSeconds { get; init; }

    /// <summary>Id of the "Liked Songs" playlist (the old app kept it in Java preferences as <c>liked_playlist_id</c>).</summary>
    public long? LikedPlaylistId { get; init; }

    // ---- AI (device-specific; API keys are never here, they live in ISecretStore) ----

    /// <summary>Cloud (a provider below) or a model on this computer, for Discover and "Name that song".</summary>
    public Ai.AiEngine AiEngine { get; init; } = Ai.AiEngine.Cloud;

    /// <summary>Which service the cloud engine (and library chat) talks to.</summary>
    public Ai.AiProvider AiProvider { get; init; } = Ai.AiProvider.Mistral;

    /// <summary>Mistral model id; blank means <c>mistral-small-latest</c>.</summary>
    public string MistralModel { get; init; } = Ai.AiEndpoints.DefaultMistralModel;

    /// <summary>OpenRouter model id (e.g. "meta-llama/llama-3.3-70b-instruct:free"); null until one is chosen.</summary>
    public string? OpenRouterModel { get; init; }

    /// <summary>Base URL of the local OpenAI-compatible server (Ollama by default).</summary>
    public string LocalServerUrl { get; init; } = Ai.AiEndpoints.OllamaUrl;

    /// <summary>Model id on the local server (e.g. "llama3.2:latest"); null until one is chosen.</summary>
    public string? LocalServerModel { get; init; }

    /// <summary>Id of the on-device model to use (a catalog id, or an imported model's file name).</summary>
    public string? ActiveLocalModel { get; init; }

    /// <summary>Set once the old PC app's AI settings and keys were brought over (or found absent).</summary>
    public bool LegacyAiImported { get; init; }

    // ---- Sync with the user's other devices (the pairing itself is in ISecretStore) ----

    /// <summary>Sync on its own (after changes, on a timer); null until chosen here, then the old app's <c>sync_auto</c> (default on) applies.</summary>
    public bool? AutoSync { get; init; }

    /// <summary>"Host sync on this computer"; null until chosen here, then the old app's <c>sync_host_enabled</c> (default off) applies.</summary>
    public bool? SyncHostEnabled { get; init; }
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
