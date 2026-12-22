using System.Globalization;

namespace MusicApp.Presentation;

/// <summary>
/// Last line of defence for the Windows upgrade from the old PC app. The old app's uninstaller deletes its
/// whole install folder, which was also the data folder, so setup renames the data folder to a sibling
/// <c>MusicApp.keep-&lt;stamp&gt;</c> while it runs and moves it back afterwards. If that move back never
/// happened (setup killed, folder in use), the next start of the app finds the kept folder and brings the
/// library back. Runs only when the data folder has no database. Never deletes a user file: where both
/// sides have the same file, the kept one wins and the other is renamed <c>&lt;name&gt;.replaced-&lt;stamp&gt;</c>.
/// Never throws; everything it does or fails to do goes to <c>log</c>.
/// </summary>
public static class KeptDataFolderRecovery
{
    public const string DatabaseFileName = "music-app.db";
    public const string KeptSuffix = ".keep-";

    /// <summary>Restores the newest kept folder into <paramref name="dataDirectory"/> if needed.</summary>
    /// <returns>The kept folder the library came from, or null if nothing was restored.</returns>
    public static string? RestoreIfNeeded(string dataDirectory, Action<string> log)
    {
        try
        {
            if (File.Exists(Path.Combine(dataDirectory, DatabaseFileName))) return null;
            var full = Path.TrimEndingDirectorySeparator(Path.GetFullPath(dataDirectory));
            var parent = Path.GetDirectoryName(full);
            if (parent is null || !Directory.Exists(parent)) return null;

            var prefix = Path.GetFileName(full) + KeptSuffix;
            var kept = Directory.EnumerateDirectories(parent, prefix + "*")
                .Where(d => Path.GetFileName(d).StartsWith(prefix, StringComparison.OrdinalIgnoreCase))
                .Where(d => File.Exists(Path.Combine(d, DatabaseFileName)))
                // The stamp is yyyymmdd-hhnnss, so the name sorts by age.
                .OrderByDescending(d => Path.GetFileName(d), StringComparer.OrdinalIgnoreCase)
                .FirstOrDefault();
            if (kept is null) return null;

            log($"No library in {full}, but setup left one in {kept}: moving it back");
            var stamp = DateTime.Now.ToString("yyyyMMdd-HHmmss", CultureInfo.InvariantCulture);

            if (!Directory.Exists(full) && !File.Exists(full))
            {
                Directory.Move(kept, full);
                log($"Restored the library from {kept}");
                return kept;
            }

            if (!Directory.Exists(full))
            {
                log($"Could not restore {kept}: {full} is not a folder. Nothing was changed.");
                return null;
            }

            Merge(kept, full, stamp, log);
            if (RemoveIfEmpty(kept)) log($"Removed the now empty {kept}");
            else log($"Some files could not be moved and are still in {kept}");
            log($"Restored the library from {kept}");
            return kept;
        }
        catch (Exception ex)
        {
            log($"Could not restore a kept library folder: {ex}");
            return null;
        }
    }

    /// <summary>Moves everything in <paramref name="from"/> into <paramref name="into"/>; <paramref name="from"/> wins.</summary>
    private static void Merge(string from, string into, string stamp, Action<string> log)
    {
        foreach (var dir in Directory.GetDirectories(from))
        {
            var target = Path.Combine(into, Path.GetFileName(dir));
            try
            {
                if (File.Exists(target)) File.Move(target, Aside(target, stamp));
                if (!Directory.Exists(target))
                {
                    Directory.Move(dir, target);
                    continue;
                }
            }
            catch (Exception ex)
            {
                log($"Could not move {dir} to {target}: {ex.Message}");
                continue;
            }
            Merge(dir, target, stamp, log);
            RemoveIfEmpty(dir);
        }

        foreach (var file in Directory.GetFiles(from))
        {
            var target = Path.Combine(into, Path.GetFileName(file));
            try
            {
                if (File.Exists(target)) File.Move(target, Aside(target, stamp));
                else if (Directory.Exists(target)) Directory.Move(target, Aside(target, stamp));
                File.Move(file, target);
            }
            catch (Exception ex)
            {
                log($"Could not move {file} to {target}: {ex.Message}");
            }
        }
    }

    private static string Aside(string path, string stamp)
    {
        var candidate = $"{path}.replaced-{stamp}";
        for (var i = 2; File.Exists(candidate) || Directory.Exists(candidate); i++)
        {
            candidate = $"{path}.replaced-{stamp}-{i}";
        }
        return candidate;
    }

    /// <summary>Deletes <paramref name="dir"/> only if no file is left anywhere inside it.</summary>
    private static bool RemoveIfEmpty(string dir)
    {
        try
        {
            if (Directory.EnumerateFiles(dir, "*", SearchOption.AllDirectories).Any()) return false;
            foreach (var sub in Directory.GetDirectories(dir)) RemoveIfEmpty(sub);
            Directory.Delete(dir, recursive: false);
            return true;
        }
        catch (Exception)
        {
            return false;
        }
    }
}
