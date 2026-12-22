namespace MusicApp.Core.Settings;

/// <summary>Settings in a JSON file. Thread-safe; saves atomically; a corrupt file is kept as <c>.bad</c>.</summary>
public sealed class JsonSettingsStore : ISettingsStore
{
    public JsonSettingsStore(string file) => throw new NotImplementedException();

#pragma warning disable CS0067
    public event EventHandler<AppSettings>? Changed;
#pragma warning restore CS0067

    public AppSettings Current => throw new NotImplementedException();

    public void Update(Func<AppSettings, AppSettings> change) => throw new NotImplementedException();
}
