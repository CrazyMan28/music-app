using System.Text.Json;

namespace MusicApp.Presentation.Shell;

/// <summary>A point on the desktop, in physical pixels (screens left of or above the main one are negative).</summary>
public readonly record struct ScreenPoint(int X, int Y);

/// <summary>A rectangle on the desktop, in physical pixels.</summary>
public readonly record struct ScreenRect(int X, int Y, int Width, int Height)
{
    public long Overlap(ScreenRect other)
    {
        var w = Math.Min(X + Width, other.X + other.Width) - Math.Max(X, other.X);
        var h = Math.Min(Y + Height, other.Y + other.Height) - Math.Max(Y, other.Y);
        return w > 0 && h > 0 ? (long)w * h : 0;
    }
}

/// <summary>Where a small window (the mini player) opens: where the user left it, kept on a screen that still exists.</summary>
public static class WindowPlacement
{
    /// <param name="saved">Where it was last time, or null the first time.</param>
    /// <param name="workAreas">The screens' work areas (without the taskbar); the main screen first.</param>
    public static ScreenRect Place(ScreenPoint? saved, int width, int height, IReadOnlyList<ScreenRect> workAreas, int margin)
    {
        if (workAreas.Count == 0) return saved is { } p ? new ScreenRect(p.X, p.Y, width, height) : new ScreenRect(0, 0, width, height);

        if (saved is { } point)
        {
            var wanted = new ScreenRect(point.X, point.Y, width, height);
            var best = workAreas.MaxBy(a => a.Overlap(wanted));
            if (best.Overlap(wanted) > 0) return Inside(best, point.X, point.Y, width, height);
        }

        var main = workAreas[0];
        return Inside(main, main.X + main.Width - width - margin, main.Y + main.Height - height - margin, width, height);
    }

    private static ScreenRect Inside(ScreenRect area, int x, int y, int width, int height)
    {
        width = Math.Min(width, area.Width);
        height = Math.Min(height, area.Height);
        x = Math.Clamp(x, area.X, area.X + area.Width - width);
        y = Math.Clamp(y, area.Y, area.Y + area.Height - height);
        return new ScreenRect(x, y, width, height);
    }
}

/// <summary>Remembers a window's position in a small JSON file. Never throws: a lost position just means the default one.</summary>
public sealed class WindowPositionStore(string file)
{
    private sealed record Saved(int X, int Y);

    public ScreenPoint? Load()
    {
        try
        {
            if (!File.Exists(file)) return null;
            var saved = JsonSerializer.Deserialize<Saved>(File.ReadAllText(file));
            return saved is null ? null : new ScreenPoint(saved.X, saved.Y);
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException or JsonException)
        {
            return null;
        }
    }

    public void Save(ScreenPoint point)
    {
        try
        {
            Directory.CreateDirectory(Path.GetDirectoryName(Path.GetFullPath(file))!);
            var temp = file + ".tmp";
            File.WriteAllText(temp, JsonSerializer.Serialize(new Saved(point.X, point.Y)));
            File.Move(temp, file, overwrite: true);
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException)
        {
            // Next time it opens in the corner.
        }
    }
}
