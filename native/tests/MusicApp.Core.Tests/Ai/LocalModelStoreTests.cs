using System.Net;
using MusicApp.Core.Ai;
using MusicApp.Core.Tests.Fakes;

namespace MusicApp.Core.Tests.Ai;

// DesktopLocalModelStoreTest.kt: GGUF models in <data>/models, same file names as the old app.
public sealed class LocalModelStoreTests : IAsyncDisposable
{
    private const string Base = "https://models.test";
    private readonly TempDirectory _dir = new();
    private readonly FakeHttpHandler _http = new();
    private readonly FakeSettingsStore _settings = new();
    private readonly byte[] _body = Enumerable.Range(0, 3 * 1024 * 1024).Select(i => (byte)i).ToArray().Gguf();
    private readonly List<string> _released = [];
    private long _freeSpace = long.MaxValue;
    private readonly LocalModelStore _store;

    public LocalModelStoreTests()
    {
        _http.Files[$"{Base}/tiny.gguf"] = _body;
        _store = new LocalModelStore(ModelsDir, _settings, new ModelFileDownloader(new HttpClient(_http)), new LocalModelStoreOptions
        {
            Catalog = [Spec("tiny", "tiny.gguf", $"{Base}/tiny.gguf", _body.Length)],
            FreeSpace = () => _freeSpace,
            ReleaseFile = (path, _) => { _released.Add(path); return Task.FromResult<IDisposable?>(null); },
        });
    }

    public async ValueTask DisposeAsync()
    {
        await _store.DisposeAsync();
        _dir.Dispose();
    }

    private string ModelsDir => Path.Combine(_dir.Path, "models");

    private static LocalModelSpec Spec(string id, string file, string url, long size) =>
        new(id, $"Model {id}", "tagline", size, 4, url, file, ChatFormat.ChatMl, "MIT", Sha256: null);

    private void Write(string name, byte[] bytes)
    {
        Directory.CreateDirectory(ModelsDir);
        File.WriteAllBytes(Path.Combine(ModelsDir, name), bytes);
    }

    [Fact]
    public void The_default_models_folder_is_the_old_apps()
    {
        var paths = new MusicApp.Core.Platform.AppPaths("/data/musicapp");
        Assert.Equal(Path.Combine("/data/musicapp", "models"), LocalModelStore.ModelsDirectoryFor(paths));
    }

    [Fact]
    public void Finds_catalog_and_imported_gguf_files_but_not_partial_or_phone_files()
    {
        Write("tiny.gguf", _body);
        Write("my-llama.gguf", new byte[10]);
        Write("half.gguf.part", new byte[10]);
        Write("phone.task", new byte[10]);
        Write("other.gguf.meta.json", "{\"name\":\"x\"}"u8.ToArray());
        Write("named.gguf", new byte[10]);
        Write("named.gguf.meta.json", """{"name":"Nice Name","format":"PHI","maxTokens":2048}"""u8.ToArray());

        _store.Refresh();

        Assert.Equal(["tiny", "my-llama.gguf", "Nice Name"], _store.Installed.Select(m => m.Id == "named.gguf" ? m.Name : m.Id));
        Assert.Equal([false, true, true], _store.Installed.Select(m => m.Custom));
        Assert.Equal("Model tiny", _store.Installed[0].Name);
        var named = _store.Installed.Single(m => m.Id == "named.gguf");
        Assert.Equal((ChatFormat.Phi, 2048), (named.Format, named.MaxTokens));
        Assert.Equal(4096, _store.Installed.Single(m => m.Id == "my-llama.gguf").MaxTokens);
    }

    [Fact]
    public async Task A_download_installs_the_model_and_makes_the_first_one_active()
    {
        var changes = 0;
        _store.Changed += (_, _) => Interlocked.Increment(ref changes);

        _http.Gate = new TaskCompletionSource(); // hold the transfer: on a free pool it could finish before the next line
        _store.Download(_store.Catalog[0]);
        Assert.Equal(ModelDownloadState.Queued, _store.Downloads["tiny"].State);
        _http.Gate.SetResult();
        await _store.WhenIdleAsync();

        var active = _store.ActiveModel!;
        Assert.Equal("tiny", active.Id);
        Assert.Equal(_body.Length, new FileInfo(active.FilePath).Length);
        Assert.Equal(Path.Combine(ModelsDir, "tiny.gguf"), active.FilePath);
        Assert.Equal("tiny", _settings.Current.ActiveLocalModel);
        Assert.Empty(_store.Downloads);
        Assert.True(changes >= 3);
    }

    [Fact]
    public async Task Download_progress_is_reported()
    {
        var running = new List<ModelDownload>();
        _store.Changed += (_, _) => { if (_store.Downloads.TryGetValue("tiny", out var d) && d.State == ModelDownloadState.Running) lock (running) running.Add(d); };

        _store.Download(_store.Catalog[0]);
        await _store.WhenIdleAsync();

        var first = running[0];
        Assert.True(first.Bytes > 0);
        Assert.Equal(_body.Length, first.Total);
        Assert.InRange(first.Fraction!.Value, 0.0, 1.0);
    }

    [Fact]
    public async Task A_failed_download_shows_why_until_dismissed()
    {
        _http.Errors[$"{Base}/tiny.gguf"] = HttpStatusCode.NotFound;
        _store.Download(_store.Catalog[0]);
        await _store.WhenIdleAsync();

        var failed = _store.Downloads["tiny"];
        Assert.Equal(ModelDownloadState.Failed, failed.State);
        Assert.Equal("Model file not found (HTTP 404).", failed.Error);
        _store.DismissFailure("tiny");
        Assert.Empty(_store.Downloads);
    }

    [Fact]
    public async Task Not_enough_free_space_is_refused_before_downloading()
    {
        _freeSpace = 1000;
        _store.Download(_store.Catalog[0]);
        await _store.WhenIdleAsync();

        Assert.Equal("Not enough free space - this model needs 3 MB.", _store.Downloads["tiny"].Error);
        Assert.Empty(_http.Requests);
    }

    [Fact]
    public async Task Cancelling_a_download_throws_the_partial_file_away()
    {
        _http.Gate = new TaskCompletionSource();
        _store.Download(_store.Catalog[0]);
        while (_http.RequestCount == 0) await Task.Delay(5);

        _store.Cancel("tiny");
        await _store.WhenIdleAsync();

        Assert.Empty(_store.Downloads);
        Assert.False(File.Exists(Path.Combine(ModelsDir, "tiny.gguf.part")));
        Assert.False(File.Exists(Path.Combine(ModelsDir, "tiny.gguf")));
        Assert.Null(_store.ActiveModel);
    }

    [Fact]
    public async Task Starting_the_same_download_twice_runs_it_once()
    {
        _http.Gate = new TaskCompletionSource();
        _store.Download(_store.Catalog[0]);
        _store.Download(_store.Catalog[0]);
        _http.Gate.SetResult();
        await _store.WhenIdleAsync();
        Assert.Equal(1, _http.RequestCount);
    }

    [Fact]
    public async Task Cancelling_and_restarting_right_away_never_corrupts_the_partial_file()
    {
        _http.Gate = new TaskCompletionSource();
        _store.Download(_store.Catalog[0]);
        while (_http.RequestCount == 0) await Task.Delay(5);
        _store.Cancel("tiny");
        _http.Gate = null;
        _store.Download(_store.Catalog[0]);
        await _store.WhenIdleAsync();

        Assert.Equal(_body, File.ReadAllBytes(Path.Combine(ModelsDir, "tiny.gguf")));
        Assert.Empty(_store.Downloads);
    }

    [Fact]
    public async Task Deleting_the_active_model_frees_it_in_the_engine_first_and_clears_the_pick()
    {
        Write("tiny.gguf", _body);
        _store.Refresh();
        _store.SetActive("tiny");
        var model = _store.ActiveModel!;

        Assert.True(await _store.DeleteAsync(model));

        Assert.Equal([model.FilePath], _released);
        Assert.False(File.Exists(model.FilePath));
        Assert.Null(_settings.Current.ActiveLocalModel);
        Assert.Empty(_store.Installed);
    }

    [Fact]
    public async Task Importing_a_gguf_file_copies_it_in_and_uses_it()
    {
        var pickedDir = Path.Combine(_dir.Path, "picked");
        Directory.CreateDirectory(pickedDir);
        var picked = Path.Combine(pickedDir, "Llama 3.2 3B.gguf");
        File.WriteAllBytes(picked, new byte[2048]);

        Assert.Null(await _store.ImportFileAsync(picked));

        var model = Assert.Single(_store.Installed);
        Assert.Equal("Llama_3.2_3B", model.Name);
        Assert.True(model.Custom);
        Assert.Equal(model.Id, _settings.Current.ActiveLocalModel);
        Assert.True(File.Exists(picked)); // the user's own file is left where it was
        Assert.Equal("""{"name":"Llama_3.2_3B","format":"CHATML","maxTokens":4096}""", File.ReadAllText(model.FilePath + ".meta.json"));
        Assert.Null(_store.Import);
    }

    [Fact]
    public async Task Importing_a_phone_model_explains_what_to_pick_instead()
    {
        var picked = Path.Combine(_dir.Path, "Qwen.task");
        File.WriteAllBytes(picked, new byte[10]);
        Assert.Equal(ModelFiles.FileProblem("Qwen.task"), await _store.ImportFileAsync(picked));
        Assert.Empty(_store.Installed);
    }

    [Fact]
    public async Task Download_links_are_checked()
    {
        _http.Files[$"{Base}/files/custom-model.gguf?download=true"] = _body;
        Assert.Equal("That doesn't look like a web link.", _store.DownloadFromUrl("not a link"));
        Assert.Equal(ModelFiles.FileProblem("model.task"), _store.DownloadFromUrl($"{Base}/model.task"));
        Assert.Null(_store.DownloadFromUrl($"{Base}/files/custom-model.gguf?download=true"));
        await _store.WhenIdleAsync();

        var model = Assert.Single(_store.Installed);
        Assert.Equal("custom-model.gguf", model.Id);
        Assert.True(model.Custom);
        Assert.Equal("custom-model", model.Name);
    }

    [Fact]
    public void A_phone_model_pick_does_not_count_as_an_active_model()
    {
        Write("tiny.gguf", _body);
        _settings.Update(s => s with { ActiveLocalModel = "qwen2.5-1.5b" }); // a phone catalog id
        _store.Refresh();
        Assert.Equal("tiny", _store.ActiveModel!.Id); // falls back to an installed computer model
    }

    [Fact]
    public void Storage_used_counts_the_models_folder()
    {
        Write("tiny.gguf", _body);
        Write("x.gguf", new byte[10]);
        _store.Refresh();
        Assert.Equal(_body.Length + 10, _store.StorageUsed());
        Assert.Equal(_body.Length, _store.SizeOf(_store.Installed[0]));
    }
}
