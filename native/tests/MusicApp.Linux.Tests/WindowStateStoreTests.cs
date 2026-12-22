using MusicApp.Linux.Ui;

namespace MusicApp.Linux.Tests;

public sealed class WindowStateStoreTests : IDisposable
{
    private readonly string _dir = Directory.CreateTempSubdirectory("musicapp-win-").FullName;
    public void Dispose() => Directory.Delete(_dir, recursive: true);

    [Fact]
    public void Remembers_sizes_between_runs()
    {
        var file = Path.Combine(_dir, "window-state.json");
        new WindowStateStore(file).Save("mini", 420, 140);
        Assert.Equal((420, 140), new WindowStateStore(file).Size("mini", 360, 120));
    }

    [Fact]
    public void Unknown_or_broken_gives_the_default()
    {
        var file = Path.Combine(_dir, "window-state.json");
        Assert.Equal((360, 120), new WindowStateStore(file).Size("mini", 360, 120));
        File.WriteAllText(file, "{not json");
        Assert.Equal((360, 120), new WindowStateStore(file).Size("mini", 360, 120));
    }

    [Fact]
    public void Nonsense_sizes_are_ignored()
    {
        var file = Path.Combine(_dir, "window-state.json");
        var store = new WindowStateStore(file);
        store.Save("mini", -5, 99999);
        Assert.Equal((360, 120), store.Size("mini", 360, 120));
    }
}
