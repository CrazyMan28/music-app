using System.Text.Json;
using System.Text.Json.Serialization;
using MusicApp.Core.Platform;
using MusicApp.Core.Settings;

namespace MusicApp.Core.Ai;

public enum ModelDownloadState { Queued, Running, Failed }

/// <summary>A download in progress or failed. Finished ones just show up in <see cref="LocalModelStore.Installed"/>.</summary>
/// <param name="Error">Why it failed, for <see cref="ModelDownloadState.Failed"/>.</param>
public sealed record ModelDownload(string Id, ModelDownloadState State, long Bytes = 0, long Total = 0, string? Error = null)
{
    public double? Fraction => Total > 0 ? Math.Clamp((double)Bytes / Total, 0, 1) : null;
}

/// <summary>Progress of copying a picked model file into the models folder.</summary>
public sealed record ModelImport(string Name, long Bytes, long Total);

public sealed record LocalModelStoreOptions
{
    /// <summary>Defaults to <see cref="LocalModelCatalog.Gguf"/>.</summary>
    public IReadOnlyList<LocalModelSpec>? Catalog { get; init; }

    /// <summary>Free bytes on the models folder's disk. Defaults to the drive's available space.</summary>
    public Func<long>? FreeSpace { get; init; }

    /// <summary>
    /// Called with a model's path before it is deleted, so the engine lets go of it first (Windows can't delete a
    /// memory-mapped file). <see cref="CoreServices"/> wires this to the on-device engine.
    /// </summary>
    public Func<string, CancellationToken, Task<IDisposable?>>? ReleaseFile { get; init; }
}

/// <summary>
/// GGUF models for the on-device engine in <c>&lt;data&gt;/models</c>, the old PC app's folder and file names
/// (DesktopLocalModelStore.kt). Downloads resume after a dropped connection or an app restart (the <c>.part</c>
/// stays); <see cref="Cancel"/> throws the partial file away. Custom models (imported or from a link) get a
/// <c>.meta.json</c> sidecar. The active pick is <see cref="AppSettings.ActiveLocalModel"/>. Thread-safe;
/// <see cref="Changed"/> is raised on any thread.
/// </summary>
public sealed class LocalModelStore : IActiveModelSource, IAsyncDisposable
{
    public const string MetaSuffix = ".meta.json";

    /// <summary>Context for imported models: enough for the prompts, small enough for any computer's RAM.</summary>
    public const int CustomMaxTokens = 4096;

    /// <summary>Room left over after a model lands, so the disk isn't pushed to zero free space.</summary>
    public const long FreeSpaceMargin = 500L * 1024 * 1024;

    private const long ImportReportEveryBytes = 8L * 1024 * 1024;

    private static readonly JsonSerializerOptions MetaJson = new()
    {
        PropertyNameCaseInsensitive = true,
        Encoder = System.Text.Encodings.Web.JavaScriptEncoder.UnsafeRelaxedJsonEscaping,
    };

    private readonly string _dir;
    private readonly ISettingsStore _settings;
    private readonly ModelFileDownloader _downloader;
    private readonly Func<long> _freeSpace;
    private readonly Func<string, CancellationToken, Task<IDisposable?>> _release;
    private readonly Lock _gate = new();
    private readonly Dictionary<string, Job> _jobs = new();
    private IReadOnlyDictionary<string, ModelDownload> _downloads = new Dictionary<string, ModelDownload>();
    private IReadOnlyList<InstalledModel> _installed;
    private ModelImport? _import;
    private bool _disposed;

    public LocalModelStore(string modelsDirectory, ISettingsStore settings, ModelFileDownloader downloader, LocalModelStoreOptions? options = null)
    {
        _dir = modelsDirectory;
        _settings = settings;
        _downloader = downloader;
        Catalog = options?.Catalog ?? LocalModelCatalog.Gguf;
        _freeSpace = options?.FreeSpace ?? DriveFreeSpace;
        _release = options?.ReleaseFile ?? ((_, _) => Task.FromResult<IDisposable?>(null));
        _installed = Scan();
    }

    /// <summary><c>&lt;data&gt;/models</c>, where the old PC app kept its models.</summary>
    public static string ModelsDirectoryFor(AppPaths paths) => Path.Combine(paths.DataDirectory, "models");

    public event EventHandler? Changed;

    public string Directory => _dir;
    public IReadOnlyList<LocalModelSpec> Catalog { get; }

    /// <summary>Catalog models found in the folder (catalog order), then custom ones by name.</summary>
    public IReadOnlyList<InstalledModel> Installed { get { lock (_gate) return _installed; } }

    /// <summary>The picked model if it is installed, else the first installed one (a phone's pick never matches).</summary>
    public InstalledModel? ActiveModel
    {
        get
        {
            var installed = Installed;
            var id = _settings.Current.ActiveLocalModel;
            return installed.FirstOrDefault(m => m.Id == id) ?? installed.FirstOrDefault();
        }
    }

    /// <summary>Running, queued and failed downloads by model id.</summary>
    public IReadOnlyDictionary<string, ModelDownload> Downloads { get { lock (_gate) return _downloads; } }

    /// <summary>The import in progress, if any.</summary>
    public ModelImport? Import { get { lock (_gate) return _import; } }

    /// <summary>Looks at the folder again (after files changed outside the app).</summary>
    public void Refresh()
    {
        Rescan();
        RaiseChanged();
    }

    public void SetActive(string? id)
    {
        _settings.Update(s => s with { ActiveLocalModel = id });
        RaiseChanged();
    }

    public void Download(LocalModelSpec spec) => Start(spec.Id, spec.Url, spec.FileName, meta: null, spec.SizeBytes, spec.Sha256);

    /// <summary>Starts downloading a custom model from a link; null when started, else what is wrong with the link.</summary>
    public string? DownloadFromUrl(string url)
    {
        var clean = url.Trim();
        if (!Uri.TryCreate(clean, UriKind.Absolute, out var uri) || (uri.Scheme != Uri.UriSchemeHttp && uri.Scheme != Uri.UriSchemeHttps)
            || string.IsNullOrWhiteSpace(uri.Host))
        {
            return "That doesn't look like a web link.";
        }
        var last = Uri.UnescapeDataString(uri.AbsolutePath[(uri.AbsolutePath.LastIndexOf('/') + 1)..]);
        if (string.IsNullOrWhiteSpace(last)) return "Link must point to a .gguf model file.";
        var fileName = ModelFiles.SanitizeFileName(last);
        if (ModelFiles.FileProblem(fileName) is { } problem) return problem;
        if (Catalog.FirstOrDefault(spec => string.Equals(spec.FileName, fileName, StringComparison.OrdinalIgnoreCase)) is { } builtIn)
            return $"{fileName} is the built-in {builtIn.Name} - download it from the list instead.";
        if (File.Exists(Path.Combine(_dir, fileName)))
            return $"A model file named {fileName} is already on this computer. Delete it first, or use a link to another file.";
        lock (_gate)
        {
            if (_disposed) return "The app is closing.";
            if (_jobs.TryGetValue(fileName, out var running) && running.IsActive) return $"{fileName} is already downloading.";
        }
        var meta = new CustomModelMeta(Path.GetFileNameWithoutExtension(fileName), ChatFormats.GuessFromFileName(fileName).StorageName(), CustomMaxTokens);
        Start(fileName, clean, fileName, meta, expectedBytes: 0, sha256: null);
        return null;
    }

    /// <summary>
    /// Starts (or resumes) the download of <paramref name="id"/>. A cancelled job for the same id may still be winding
    /// down, so the new one waits for it before reading how much of the <c>.part</c> it can resume from, and an old
    /// job only cleans up while it is still the current one for the id (a quick cancel-and-retry must never delete
    /// the <c>.part</c> under the new job).
    /// </summary>
    private void Start(string id, string url, string fileName, CustomModelMeta? meta, long expectedBytes, string? sha256)
    {
        lock (_gate)
        {
            if (_disposed) return; // the app is closing: nothing new starts
            _jobs.TryGetValue(id, out var previous);
            if (previous is { IsActive: true }) return;
            var job = new Job();
            _jobs[id] = job;
            SetDownload(id, new ModelDownload(id, ModelDownloadState.Queued));
            job.Task = Task.Run(() => RunAsync(job, previous, id, url, fileName, meta, expectedBytes, sha256));
        }
        RaiseChanged();
    }

    private async Task RunAsync(Job job, Job? previous, string id, string url, string fileName, CustomModelMeta? meta, long expectedBytes, string? sha256)
    {
        if (previous?.Task is { } earlier) await earlier.ConfigureAwait(ConfigureAwaitOptions.SuppressThrowing);
        var target = Path.Combine(_dir, fileName);
        var part = target + ModelFileDownloader.PartSuffix;
        var ct = job.Cts.Token;
        try
        {
            ct.ThrowIfCancellationRequested();
            System.IO.Directory.CreateDirectory(_dir);
            var partBytes = File.Exists(part) ? new FileInfo(part).Length : 0;
            if (expectedBytes > 0 && expectedBytes - partBytes + FreeSpaceMargin > _freeSpace())
            {
                throw new ModelDownloadException($"Not enough free space - this model needs {ModelFiles.FormatBytes(expectedBytes)}.");
            }
            await _downloader.DownloadAsync(url, target, expectedBytes, sha256, (bytes, total) =>
            {
                if (UpdateIfCurrent(job, id, new ModelDownload(id, ModelDownloadState.Running, bytes, total))) RaiseChanged();
            }, ct).ConfigureAwait(false);
            if (meta is not null) await File.WriteAllTextAsync(target + MetaSuffix, JsonSerializer.Serialize(meta, MetaJson), ct).ConfigureAwait(false);
            // First model in: make it the one the AI uses. Saved before it shows up as installed.
            if (ActiveModel is null || _settings.Current.ActiveLocalModel is null) _settings.Update(s => s with { ActiveLocalModel = id });
            Rescan();
            UpdateIfCurrent(job, id, null);
        }
        catch (Exception) when (ct.IsCancellationRequested)
        {
            // Cancelled (a closed stream may surface as an IOException). A newer download of the same model owns the state and the .part now. At shutdown the .part stays to resume.
            bool current;
            lock (_gate) current = IsCurrent(job, id) && !_disposed;
            if (current)
            {
                UpdateIfCurrent(job, id, null);
                TryDelete(part);
                TryDelete(target + ModelFileDownloader.SourceSuffix);
            }
        }
        catch (Exception e)
        {
            UpdateIfCurrent(job, id, new ModelDownload(id, ModelDownloadState.Failed, Error: ModelFileDownloader.Describe(e)));
        }
        RaiseChanged();
    }

    private bool IsCurrent(Job job, string id) => _jobs.TryGetValue(id, out var current) && ReferenceEquals(current, job);

    /// <summary>Sets (or with null, removes) the download entry while <paramref name="job"/> is still the current one.</summary>
    private bool UpdateIfCurrent(Job job, string id, ModelDownload? state)
    {
        lock (_gate)
        {
            if (!IsCurrent(job, id) || job.Cts.IsCancellationRequested && state is not null) return false;
            SetDownload(id, state);
            return true;
        }
    }

    private void SetDownload(string id, ModelDownload? state)
    {
        var next = new Dictionary<string, ModelDownload>(_downloads);
        if (state is null) next.Remove(id);
        else next[id] = state;
        _downloads = next;
    }

    public void Cancel(string id)
    {
        lock (_gate)
        {
            if (_disposed) return;
            if (_jobs.TryGetValue(id, out var job)) job.Cts.Cancel();
            SetDownload(id, null);
        }
        RaiseChanged();
    }

    public void DismissFailure(string id)
    {
        lock (_gate)
        {
            if (_disposed) return;
            if (_downloads.TryGetValue(id, out var d) && d.State == ModelDownloadState.Failed) SetDownload(id, null);
        }
        RaiseChanged();
    }

    /// <summary>
    /// Frees the model in the engine first (whether or not it is the active one: the engine keeps the last-used
    /// model warm for a while), then deletes it. False when the file couldn't be deleted (another app has it open).
    /// </summary>
    public async Task<bool> DeleteAsync(InstalledModel model, CancellationToken ct = default)
    {
        // The hold keeps the engine from loading the file again until it is deleted.
        using var hold = await _release(model.FilePath, ct).ConfigureAwait(false);
        try
        {
            File.Delete(model.FilePath);
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException)
        {
            return false;
        }
        if (File.Exists(model.FilePath)) return false;
        TryDelete(model.FilePath + MetaSuffix);
        if (_settings.Current.ActiveLocalModel == model.Id) _settings.Update(s => s with { ActiveLocalModel = null });
        Rescan();
        RaiseChanged();
        return true;
    }

    /// <summary>Copies a picked <c>.gguf</c> file in (the user's file stays where it is) and makes it active; null on success, else why not.</summary>
    public async Task<string?> ImportFileAsync(string path, CancellationToken ct = default)
    {
        var sourceName = Path.GetFileName(path);
        if (ModelFiles.FileProblem(sourceName) is { } problem) return problem;
        var fileName = ModelFiles.SanitizeFileName(sourceName);
        var name = Path.GetFileNameWithoutExtension(fileName);
        long size;
        try
        {
            size = new FileInfo(path).Length;
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException)
        {
            return $"Import failed: {e.Message}";
        }
        System.IO.Directory.CreateDirectory(_dir);
        if (size + FreeSpaceMargin > _freeSpace()) return $"Not enough free space - this model needs {ModelFiles.FormatBytes(size)}.";
        lock (_gate)
        {
            if (_import is not null) return "Already importing a model.";
            _import = new ModelImport(name, 0, size);
        }
        RaiseChanged();
        var target = Path.Combine(_dir, fileName);
        var temp = target + ".importing";
        try
        {
            var input = new FileStream(path, FileMode.Open, FileAccess.Read, FileShare.Read, 1 << 20, useAsync: true);
            await using (input.ConfigureAwait(false))
            {
                var output = new FileStream(temp, FileMode.Create, FileAccess.Write, FileShare.None, 1 << 20, useAsync: true);
                await using (output.ConfigureAwait(false))
                {
                    var buffer = new byte[1024 * 1024];
                    long copied = 0, lastReport = 0;
                    int read;
                    while ((read = await input.ReadAsync(buffer, ct).ConfigureAwait(false)) > 0)
                    {
                        await output.WriteAsync(buffer.AsMemory(0, read), ct).ConfigureAwait(false);
                        copied += read;
                        if (copied - lastReport >= ImportReportEveryBytes)
                        {
                            lastReport = copied;
                            lock (_gate) _import = new ModelImport(name, copied, size);
                            RaiseChanged();
                        }
                    }
                }
            }
            try
            {
                File.Move(temp, target, overwrite: true);
            }
            catch (Exception e) when (e is IOException or UnauthorizedAccessException)
            {
                return "Couldn't save the model.";
            }
            var meta = new CustomModelMeta(name, ChatFormats.GuessFromFileName(fileName).StorageName(), CustomMaxTokens);
            await File.WriteAllTextAsync(target + MetaSuffix, JsonSerializer.Serialize(meta, MetaJson), CancellationToken.None).ConfigureAwait(false);
            Rescan();
            _settings.Update(s => s with { ActiveLocalModel = fileName });
            return null;
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException)
        {
            return $"Import failed: {e.Message}";
        }
        finally
        {
            TryDelete(temp);
            lock (_gate) _import = null;
            RaiseChanged();
        }
    }

    /// <summary>Bytes the models folder holds (models, sidecars and partial downloads).</summary>
    public long StorageUsed()
    {
        try
        {
            return System.IO.Directory.Exists(_dir) ? new DirectoryInfo(_dir).EnumerateFiles().Sum(f => f.Length) : 0;
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException)
        {
            return 0;
        }
    }

    public long SizeOf(InstalledModel model) => File.Exists(model.FilePath) ? new FileInfo(model.FilePath).Length : 0;

    /// <summary>Free bytes on the models folder's disk.</summary>
    public long FreeSpace() => _freeSpace();

    /// <summary>Waits for every download started so far to finish or stop.</summary>
    public async Task WhenIdleAsync()
    {
        while (true)
        {
            Task[] running;
            lock (_gate) running = _jobs.Values.Select(j => j.Task).OfType<Task>().Where(t => !t.IsCompleted).ToArray();
            if (running.Length == 0) return;
            await Task.WhenAll(running).ConfigureAwait(ConfigureAwaitOptions.SuppressThrowing);
        }
    }

    /// <summary>Stops downloads, keeping their <c>.part</c> files so they resume next time.</summary>
    public async ValueTask DisposeAsync()
    {
        lock (_gate)
        {
            if (_disposed) return;
            _disposed = true;
            foreach (var job in _jobs.Values) job.Cts.Cancel();
        }
        await WhenIdleAsync().ConfigureAwait(false);
        lock (_gate)
        {
            foreach (var job in _jobs.Values) job.Cts.Dispose();
        }
    }

    private void Rescan()
    {
        var scanned = Scan();
        lock (_gate) _installed = scanned;
    }

    private List<InstalledModel> Scan()
    {
        if (!System.IO.Directory.Exists(_dir)) return [];
        var models = new List<InstalledModel>();
        foreach (var spec in Catalog)
        {
            var file = Path.Combine(_dir, spec.FileName);
            if (File.Exists(file)) models.Add(new InstalledModel(spec.Id, spec.Name, Path.GetFullPath(file), spec.Format, spec.MaxTokens, Custom: false));
        }
        var catalogFiles = Catalog.Select(s => s.FileName).ToHashSet(StringComparer.Ordinal);
        string[] files;
        try
        {
            files = System.IO.Directory.GetFiles(_dir);
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException)
        {
            return models;
        }
        var custom = files
            .Select(f => Path.GetFileName(f))
            .Where(name => !catalogFiles.Contains(name) && ModelFiles.FileProblem(name) is null)
            .Select(name =>
            {
                var meta = ReadMeta(Path.Combine(_dir, name + MetaSuffix));
                return new InstalledModel(name, meta?.Name ?? Path.GetFileNameWithoutExtension(name), Path.GetFullPath(Path.Combine(_dir, name)),
                    ChatFormats.ParseStorageName(meta?.Format) ?? ChatFormats.GuessFromFileName(name), meta?.MaxTokens ?? CustomMaxTokens, Custom: true);
            })
            .OrderBy(m => m.Name.ToLowerInvariant(), StringComparer.Ordinal);
        models.AddRange(custom);
        return models;
    }

    private static CustomModelMeta? ReadMeta(string path)
    {
        try
        {
            return File.Exists(path) ? JsonSerializer.Deserialize<CustomModelMeta>(File.ReadAllText(path), MetaJson) : null;
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException or JsonException)
        {
            return null;
        }
    }

    private long DriveFreeSpace()
    {
        try
        {
            System.IO.Directory.CreateDirectory(_dir);
            return new DriveInfo(Path.GetFullPath(_dir)).AvailableFreeSpace;
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException or ArgumentException)
        {
            return long.MaxValue;
        }
    }

    private static void TryDelete(string path)
    {
        try
        {
            File.Delete(path);
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException)
        {
            // Left behind; the next download of it starts over or resumes.
        }
    }

    private void RaiseChanged() => Changed?.Invoke(this, EventArgs.Empty);

    /// <summary>Sidecar for custom models, as the old app (and the phone) wrote it.</summary>
    private sealed record CustomModelMeta(
        [property: JsonPropertyName("name")] string Name,
        [property: JsonPropertyName("format")] string? Format,
        [property: JsonPropertyName("maxTokens")] int? MaxTokens);

    private sealed class Job
    {
        public CancellationTokenSource Cts { get; } = new();
        public Task? Task { get; set; }
        public bool IsActive => !Cts.IsCancellationRequested && Task is not { IsCompleted: true };
    }
}
