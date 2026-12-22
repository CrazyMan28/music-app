using MusicApp.Core;
using MusicApp.Core.Presence;

namespace MusicApp.Linux.Ui;

/// <summary>What the Discord row in Settings shows: a status line and, when useful, a button.</summary>
public sealed record DiscordView(string Subtitle, string? ButtonLabel);

/// <summary>Messages built from engine state.</summary>
public static class Notices
{
    /// <summary>Toasts for the start of the app: songs recovered from the music folder, or a library problem.</summary>
    public static IReadOnlyList<string> Startup(LibraryStartupReport report)
    {
        var toasts = new List<string>();
        if (report.Problem is { } problem)
        {
            toasts.Add(report.BackupFile is { } backup
                ? $"Library problem: {problem}. A backup is in {backup}"
                : $"Library problem: {problem}");
        }
        if (report.RecoveredSongs > 0)
            toasts.Add($"Recovered {Format.SongCount(report.RecoveredSongs)} from your music folder");
        return toasts;
    }

    public static DiscordView Discord(DiscordStatus status, bool share)
    {
        if (!share) return new("Not sharing", null);
        return status.State switch
        {
            DiscordState.Connected => new(status.UserName is { Length: > 0 } name ? $"Connected as {name}" : "Connected", null),
            DiscordState.Connecting => new("Connecting…", null),
            DiscordState.DiscordNotRunning => new("Discord isn't running. Open the Discord app, then retry.", "Retry"),
            DiscordState.Problem => new(status.Message is { Length: > 0 } m ? m : "Something went wrong", "Retry"),
            _ => new("Not connected", "Connect"),
        };
    }
}
