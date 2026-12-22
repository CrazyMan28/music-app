using System.Text.Json;
using System.Text.Json.Serialization;

namespace MusicApp.Core.Settings;

/// <summary>
/// Settings in a JSON file (<see cref="Platform.AppPaths.SettingsFile"/>). Thread-safe. Every change is
/// saved atomically (temp file, then rename over the old one). A file that cannot be read gives the
/// defaults, and is kept next to it as <c>&lt;file&gt;.bad</c> rather than overwritten unseen.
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
    private AppSettings _current;

    public JsonSettingsStore(string file)
    {
        _file = file;
        _current = Load(file);
    }

    public event EventHandler<AppSettings>? Changed;

    public AppSettings Current
    {
        get { lock (_lock) return _current; }
    }

    public void Update(Func<AppSettings, AppSettings> change)
    {
        AppSettings next;
        lock (_lock)
        {
            next = change(_current);
            if (next == _current) return;
            Save(next);
            _current = next;
        }
        Changed?.Invoke(this, next);
    }

    private static AppSettings Load(string file)
    {
        if (!File.Exists(file)) return new AppSettings();
        try
        {
            return JsonSerializer.Deserialize<AppSettings>(File.ReadAllText(file), Json) ?? throw new JsonException("null settings");
        }
        catch (Exception e) when (e is JsonException or NotSupportedException or ArgumentException)
        {
            try { File.Move(file, file + ".bad", overwrite: true); } catch (IOException) { } catch (UnauthorizedAccessException) { }
            return new AppSettings();
        }
    }

    private void Save(AppSettings settings)
    {
        var dir = Path.GetDirectoryName(Path.GetFullPath(_file));
        if (!string.IsNullOrEmpty(dir)) Directory.CreateDirectory(dir);
        var temp = _file + ".tmp";
        using (var stream = new FileStream(temp, FileMode.Create, FileAccess.Write, FileShare.None))
        {
            JsonSerializer.Serialize(stream, settings, Json);
            stream.Flush(flushToDisk: true);
        }
        File.Move(temp, _file, overwrite: true);
    }
}
