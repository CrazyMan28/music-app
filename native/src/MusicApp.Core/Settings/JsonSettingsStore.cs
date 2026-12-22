using System.Text.Json;
using System.Text.Json.Serialization;

namespace MusicApp.Core.Settings;

/// <summary>
/// Settings in a JSON file (<see cref="Platform.AppPaths.SettingsFile"/>). Thread-safe. Every change is
/// saved atomically (temp file, then rename over the old one). A file that is not valid settings gives
/// the defaults, and is kept next to it as <c>&lt;file&gt;.bad</c> rather than overwritten unseen. A file
/// that cannot be read at all (locked, no permission) also gives the defaults, but is left exactly as
/// it is and never overwritten in this session. Never throws for a file problem: it is put in
/// <see cref="Problem"/> instead and changes stay in memory.
/// </summary>
public sealed class JsonSettingsStore : ISettingsStore
{
    private static readonly JsonSerializerOptions Json = new()
    {
        WriteIndented = true,
        Converters = { new JsonStringEnumConverter() },
    };

    private readonly string _file;
    private readonly Lock _lock = new();
    private readonly bool _keepFile;
    private AppSettings _current;
    private string? _problem;

    public JsonSettingsStore(string file) : this(file, File.ReadAllText) { }

    internal JsonSettingsStore(string file, Func<string, string> readAllText)
    {
        _file = file;
        (_current, _problem, _keepFile) = Load(file, readAllText);
    }

    public event EventHandler<AppSettings>? Changed;

    public AppSettings Current
    {
        get { lock (_lock) return _current; }
    }

    /// <summary>Why the settings could not be read or saved, in words for the user; null when all is well.</summary>
    public string? Problem
    {
        get { lock (_lock) return _problem; }
    }

    public void Update(Func<AppSettings, AppSettings> change)
    {
        AppSettings next;
        lock (_lock)
        {
            next = change(_current);
            if (next == _current) return;
            if (!_keepFile)
            {
                try
                {
                    Save(next);
                }
                catch (Exception e) when (e is IOException or UnauthorizedAccessException)
                {
                    _problem = $"Your settings could not be saved ({e.Message}). Changes last until MusicApp closes.";
                    try { File.Delete(_file + ".tmp"); } catch (IOException) { } catch (UnauthorizedAccessException) { }
                }
            }
            _current = next;
        }
        Changed?.Invoke(this, next);
    }

    private static (AppSettings Settings, string? Problem, bool KeepFile) Load(string file, Func<string, string> readAllText)
    {
        if (!File.Exists(file)) return (new AppSettings(), null, false);
        string text;
        try
        {
            text = readAllText(file);
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException)
        {
            return (new AppSettings(), $"Your settings could not be read ({e.Message}). The defaults are used until MusicApp restarts; the file was left as it is.", true);
        }
        try
        {
            return (JsonSerializer.Deserialize<AppSettings>(text, Json) ?? throw new JsonException("null settings"), null, false);
        }
        catch (Exception e) when (e is JsonException or NotSupportedException or ArgumentException)
        {
            try { File.Move(file, file + ".bad", overwrite: true); } catch (IOException) { } catch (UnauthorizedAccessException) { }
            return (new AppSettings(), null, false);
        }
    }

    private void Save(AppSettings settings)
    {
        var dir = Path.GetDirectoryName(Path.GetFullPath(_file));
        if (!string.IsNullOrEmpty(dir)) Platform.AppPaths.CreateOwnerOnlyDirectory(dir);
        var temp = _file + ".tmp";
        using (var stream = new FileStream(temp, FileMode.Create, FileAccess.Write, FileShare.None))
        {
            JsonSerializer.Serialize(stream, settings, Json);
            stream.Flush(flushToDisk: true);
        }
        File.Move(temp, _file, overwrite: true);
    }
}
