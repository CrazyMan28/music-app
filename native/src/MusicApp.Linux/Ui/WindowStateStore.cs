using System.Text.Json;

namespace MusicApp.Linux.Ui;

/// <summary>Window sizes the user chose (the mini player's), in a small JSON file in the data folder.</summary>
public sealed class WindowStateStore(string file)
{
    private const int MinSize = 100, MaxSize = 10000;
    private readonly object _gate = new();

    public (int Width, int Height) Size(string window, int defaultWidth, int defaultHeight)
    {
        lock (_gate)
        {
            return Read().TryGetValue(window, out var s) && s.Length == 2 && Valid(s[0]) && Valid(s[1])
                ? (s[0], s[1])
                : (defaultWidth, defaultHeight);
        }
    }

    public void Save(string window, int width, int height)
    {
        if (!Valid(width) || !Valid(height)) return;
        lock (_gate)
        {
            var all = Read();
            all[window] = [width, height];
            try
            {
                Directory.CreateDirectory(Path.GetDirectoryName(file)!);
                var temp = file + ".tmp";
                File.WriteAllText(temp, JsonSerializer.Serialize(all));
                File.Move(temp, file, overwrite: true);
            }
            catch (Exception e) when (e is IOException or UnauthorizedAccessException)
            {
                // Only a nicety: the next start uses the default size.
            }
        }
    }

    private static bool Valid(int size) => size is >= MinSize and <= MaxSize;

    private Dictionary<string, int[]> Read()
    {
        try
        {
            return File.Exists(file) ? JsonSerializer.Deserialize<Dictionary<string, int[]>>(File.ReadAllText(file)) ?? [] : [];
        }
        catch (Exception e) when (e is JsonException or IOException or UnauthorizedAccessException)
        {
            return [];
        }
    }
}
