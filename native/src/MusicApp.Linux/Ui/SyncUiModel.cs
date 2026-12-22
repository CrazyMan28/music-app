using MusicApp.Core.Sync;
using MusicApp.Core.Sync.Engine;

namespace MusicApp.Linux.Ui;

/// <summary>What the Phone sync page says, in the old app's words (ui/sync/SyncScreen.kt), without GTK.</summary>
public static class SyncUiModel
{
    /// <summary>Above this the clock warning shows (SyncStatus.CLOCK_WARNING_MS).</summary>
    public const long ClockWarningMs = 2 * 60 * 1000L;

    /// <summary>"just now", "5 min ago", "3 h ago", "2 days ago"; a time in the future reads as just now.</summary>
    public static string RelativeTime(long then, long now)
    {
        var seconds = Math.Max(0, (now - then) / 1000);
        return seconds switch
        {
            < 45 => "just now",
            < 90 * 60 => $"{Math.Max(1, (seconds + 30) / 60)} min ago",
            < 36 * 3600 => $"{(seconds + 1800) / 3600} h ago",
            _ => $"{(seconds + 43200) / 86400} days ago",
        };
    }

    public static string StatusLine(SyncStatus status, long now)
    {
        if (status.Running) return status.Phase ?? "Syncing…";
        if (status.LastSuccessAt is { } at) return $"Last synced {RelativeTime(at, now)}";
        return IsProblem(status.LastOutcome) ? "Hasn't synced yet" : "Waiting for the first sync";
    }

    public static string HubDescription(SyncHubInfo hub) =>
        hub.IsThisComputer ? "This computer is hosting sync"
        : hub.Kind == HubKind.Pc ? "A computer running MusicApp"
        : "A relay server";

    public static string? Badge(SyncStatus status)
    {
        if (status.Running) return null;
        if (IsProblem(status.LastOutcome)) return "Needs attention";
        return status.LastSuccessAt is not null ? "Up to date" : null;
    }

    public static SyncProblemText? Problem(SyncStatus status) => status.LastOutcome switch
    {
        SyncOutcome.Offline o => new(null, status.AutoSync ? $"{o.Message}. It will keep trying on its own." : o.Message),
        SyncOutcome.Revoked => new("This device was removed",
            $"{status.Hub?.Name ?? "The hub"} no longer recognises this device. Disconnect, then connect again with a new code."),
        SyncOutcome.Failed f => new(null, f.Message),
        _ => null,
    };

    public static string? ClockWarning(SyncStatus status)
    {
        if (status.ClockSkewMs is not { } skew || Math.Abs(skew) <= ClockWarningMs) return null;
        var minutes = Math.Abs(skew) / 60_000;
        var amount = minutes >= 1 ? $"{minutes} min" : "a minute";
        return $"It is about {amount} {(skew > 0 ? "ahead of" : "behind")} {status.Hub?.Name ?? "the hub"}. " +
               "The latest edit wins, so edits made here can lose to older ones until the date and time are set automatically.";
    }

    public static string? WaitingForAudio(int songs) =>
        songs <= 0 ? null : $"{songs} {(songs == 1 ? "song is" : "songs are")} waiting to download. They come over once the host is reachable.";

    public static string DeviceSubtitle(PairedDevice device, long now) =>
        device.IsThisComputer ? "This computer"
        : $"{device.Platform} · {(device.LastSeenAt > 0 ? $"seen {RelativeTime(device.LastSeenAt, now)}" : "never synced")}";

    public static string DeviceIcon(PairedDevice device) =>
        !device.IsThisComputer && (device.Platform.Contains("android", StringComparison.OrdinalIgnoreCase)
                                   || device.Platform.Contains("ios", StringComparison.OrdinalIgnoreCase))
            ? "phone-symbolic"
            : "computer-symbolic";

    /// <summary>
    /// The code as black rectangles (one per run of dark modules in a row) on a white square of
    /// <c>Side</c> pixels, every module <paramref name="scale"/> whole pixels, inside a quiet zone of
    /// <paramref name="quietZone"/> modules. Drawn without antialiasing it is sharp at any screen scale.
    /// </summary>
    public static (int Side, IReadOnlyList<(int X, int Y, int W, int H)> Runs) QrRuns(QrMatrix qr, int scale, int quietZone)
    {
        var side = (qr.Size + 2 * quietZone) * scale;
        var runs = new List<(int, int, int, int)>();
        for (var y = 0; y < qr.Size; y++)
        {
            var x = 0;
            while (x < qr.Size)
            {
                if (!qr.IsDark(x, y))
                {
                    x++;
                    continue;
                }
                var start = x;
                while (x < qr.Size && qr.IsDark(x, y)) x++;
                runs.Add(((start + quietZone) * scale, (y + quietZone) * scale, (x - start) * scale, scale));
            }
        }
        return (side, runs);
    }

    public static int QrScale(QrMatrix qr, int size) => Math.Max(1, size / (qr.Size + 8));

    public static string Expires(long expiresAt, long now)
    {
        if (expiresAt <= now) return "Expired";
        var minutes = Math.Max(1, (expiresAt - now + 59_999) / 60_000);
        return $"Expires in {minutes} min";
    }

    private static bool IsProblem(SyncOutcome? outcome) => outcome is SyncOutcome.Offline or SyncOutcome.Revoked or SyncOutcome.Failed;
}

/// <summary>A banner: an optional title and the text.</summary>
public sealed record SyncProblemText(string? Title, string Text);
