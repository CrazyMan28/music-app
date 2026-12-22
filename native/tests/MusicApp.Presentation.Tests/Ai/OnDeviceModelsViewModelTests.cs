using System.Net;
using MusicApp.Core.Ai;
using MusicApp.Presentation.Ai;
using MusicApp.Presentation.Tests.Fakes;

namespace MusicApp.Presentation.Tests.Ai;

public sealed class OnDeviceModelsViewModelTests : IAsyncDisposable
{
    private const long Gb = 1024L * 1024 * 1024;
    private readonly string _dir = Directory.CreateTempSubdirectory("models-vm-").FullName;
    private readonly FakeSettings _settings = new();
    private readonly FakeAi _ai = new();
    private readonly QueueDispatcher _ui = new();
    private readonly GatedFiles _http = new();
    private readonly LocalModelStore _store;

    public OnDeviceModelsViewModelTests()
    {
        _http.Files["https://m.test/tiny.gguf"] = [.. "GGUF"u8, .. new byte[2044]];
        _store = new LocalModelStore(ModelsDir, _settings, new ModelFileDownloader(new HttpClient(_http)), new LocalModelStoreOptions
        {
            Catalog =
            [
                new LocalModelSpec("tiny", "Tiny", "Fast and small", 2048, 4, "https://m.test/tiny.gguf", "tiny.gguf", ChatFormat.ChatMl, "MIT", null, Recommended: true),
                new LocalModelSpec("big", "Big", "Smart", 4 * Gb + Gb / 2, 16, "https://m.test/big.gguf", "big.gguf", ChatFormat.ChatMl, "Apache-2.0", null),
            ],
            FreeSpace = () => 120 * Gb,
        });
    }

    public async ValueTask DisposeAsync()
    {
        await _store.DisposeAsync();
        try { Directory.Delete(_dir, true); } catch (IOException) { }
    }

    private string ModelsDir => Path.Combine(_dir, "models");

    private OnDeviceModelsViewModel Create() => new(_store, _ai, _ui);

    private void Write(string name, int bytes)
    {
        Directory.CreateDirectory(ModelsDir);
        File.WriteAllBytes(Path.Combine(ModelsDir, name), new byte[bytes]);
    }

    [Fact]
    public void The_catalog_shows_size_memory_and_license()
    {
        var vm = Create();
        Assert.Equal(["Tiny", "Big"], vm.Catalog.Select(c => c.Name));
        var big = vm.Catalog[1];
        Assert.Equal("4.50 GB", big.SizeText);
        Assert.Equal("Needs about 16 GB of memory · Apache-2.0", big.DetailText);
        Assert.True(vm.Catalog[0].Recommended);
        Assert.True(big.CanDownload);
        Assert.Equal("", big.StatusText);
    }

    [Fact]
    public void Row_states_follow_downloads_and_installs()
    {
        var spec = new LocalModelSpec("x", "X", "t", 100, 4, "u", "x.gguf", ChatFormat.ChatMl, "MIT", null);
        var row = new CatalogModelItem(spec);

        row.Update(installed: false, new ModelDownload("x", ModelDownloadState.Queued));
        Assert.Equal("Waiting…", row.StatusText);
        Assert.True(row.CanCancel);
        Assert.False(row.CanDownload);

        row.Update(installed: false, new ModelDownload("x", ModelDownloadState.Running, 25, 100));
        Assert.Equal("Downloading 25%", row.StatusText);
        Assert.Equal(25, row.ProgressPercent);
        Assert.False(row.IsProgressIndeterminate);

        row.Update(installed: false, new ModelDownload("x", ModelDownloadState.Failed, Error: "No internet"));
        Assert.True(row.IsFailed);
        Assert.Equal("Download failed: No internet", row.StatusText);
        Assert.True(row.CanDownload); // Retry
        Assert.False(row.CanCancel);

        row.Update(installed: true, null);
        Assert.True(row.IsInstalled);
        Assert.Equal("Downloaded", row.StatusText);
        Assert.False(row.CanDownload);
    }

    [Fact]
    public void Installed_models_show_size_and_which_is_in_use_and_Use_selects_one()
    {
        Write("tiny.gguf", 2048);
        Write("mine.gguf", 1024 * 1024);
        _store.Refresh();
        _settings.Update(s => s with { ActiveLocalModel = "tiny" });
        var vm = Create();

        Assert.Equal(["Tiny", "mine"], vm.Installed.Select(m => m.Name));
        Assert.True(vm.Installed[0].IsActive);
        Assert.Equal("2.0 KB · In use", vm.Installed[0].DetailText);
        Assert.Equal("1.0 MB · Imported", vm.Installed[1].DetailText);
        Assert.True(vm.HasInstalled);
        Assert.Equal("Models use 1.0 MB. 120.00 GB free on this drive.", vm.StorageText);
        Assert.True(vm.Catalog[0].IsInstalled);

        vm.Use(vm.Installed[1]);
        Assert.Equal("Use(mine.gguf)", _ai.Calls.Single());
    }

    [Fact]
    public async Task Delete_removes_the_file_and_the_row()
    {
        Write("mine.gguf", 10);
        _store.Refresh();
        var vm = Create();

        await vm.DeleteAsync(vm.Installed[0]).DrainingUi(_ui);

        Assert.Empty(vm.Installed);
        Assert.False(File.Exists(Path.Combine(ModelsDir, "mine.gguf")));
        Assert.Null(vm.Message);
    }

    [Fact]
    public async Task Download_shows_progress_from_the_store_and_lands_in_installed()
    {
        _http.Gate = new TaskCompletionSource();
        var vm = Create();

        vm.Download(vm.Catalog[0]);
        await WaitFor(() => _store.Downloads.ContainsKey("tiny"));
        _ui.RunAll();
        Assert.True(vm.Catalog[0].CanCancel);

        _http.Gate.SetResult();
        await _store.WhenIdleAsync();
        _ui.RunAll();

        Assert.True(vm.Catalog[0].IsInstalled);
        Assert.Equal(["Tiny"], vm.Installed.Select(m => m.Name));
    }

    [Fact]
    public async Task Cancel_and_dismiss_go_to_the_store()
    {
        _http.Gate = new TaskCompletionSource();
        var vm = Create();
        vm.Download(vm.Catalog[0]);
        await WaitFor(() => _store.Downloads.ContainsKey("tiny"));

        vm.Cancel(vm.Catalog[0]);
        await _store.WhenIdleAsync();
        _ui.RunAll();

        Assert.False(_store.Downloads.ContainsKey("tiny"));
        Assert.True(vm.Catalog[0].CanDownload);
    }

    [Fact]
    public async Task Import_copies_a_gguf_file_and_reports_problems()
    {
        var source = Path.Combine(_dir, "picked.gguf");
        File.WriteAllBytes(source, new byte[64]);
        var vm = Create();

        await vm.ImportAsync(source).DrainingUi(_ui);
        Assert.Contains(vm.Installed, m => m.Name == "picked");
        Assert.Null(vm.Message);
        Assert.False(vm.IsImporting);

        var wrong = Path.Combine(_dir, "notes.txt");
        File.WriteAllText(wrong, "x");
        await vm.ImportAsync(wrong).DrainingUi(_ui);
        Assert.NotNull(vm.Message);
    }

    private static async Task WaitFor(Func<bool> condition)
    {
        var clock = System.Diagnostics.Stopwatch.StartNew();
        while (!condition())
        {
            if (clock.Elapsed > TimeSpan.FromSeconds(10)) throw new TimeoutException();
            await Task.Delay(5);
        }
    }

    private sealed class GatedFiles : HttpMessageHandler
    {
        public Dictionary<string, byte[]> Files { get; } = [];
        public TaskCompletionSource? Gate { get; set; }

        protected override async Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken ct)
        {
            if (Gate is { } gate) await gate.Task.WaitAsync(ct);
            if (!Files.TryGetValue(request.RequestUri!.ToString(), out var body)) return new HttpResponseMessage(HttpStatusCode.NotFound);
            return new HttpResponseMessage(HttpStatusCode.OK) { Content = new ByteArrayContent(body) };
        }
    }
}
