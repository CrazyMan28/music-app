using MusicApp.Core.Playback;

namespace MusicApp.Linux.Ui;

/// <summary>The player bar's texts and icons, kept apart from the widgets.</summary>
public static class PlayerBarModel
{
    /// <summary>The sleep timer menu's choices, in minutes.</summary>
    public static IReadOnlyList<int> SleepMinutes { get; } = [15, 30, 45, 60];

    /// <summary>What the sleep timer button shows next to its icon, or null when the timer is off.</summary>
    public static string? SleepLabel(SleepTimerMode mode, TimeSpan? remaining) => mode switch
    {
        SleepTimerMode.After => Format.Duration(remaining ?? TimeSpan.Zero),
        SleepTimerMode.EndOfSong => "End of song",
        _ => null,
    };

    public static string VolumeIcon(double v) =>
        v <= 0 ? "audio-volume-muted-symbolic" : v < 0.34 ? "audio-volume-low-symbolic" : v < 0.67 ? "audio-volume-medium-symbolic" : "audio-volume-high-symbolic";
}
