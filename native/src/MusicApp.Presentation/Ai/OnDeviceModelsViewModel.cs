using System.Collections.ObjectModel;
using CommunityToolkit.Mvvm.ComponentModel;
using MusicApp.Core.Ai;

namespace MusicApp.Presentation.Ai;

/// <summary>
/// On-device models (ModelsScreen.kt): the catalog with Download, progress, Cancel and Retry/Dismiss for failures;
/// the installed models with Use and Delete; importing a <c>.gguf</c> file; and how much space they take.
/// <see cref="LocalModelStore.Changed"/> fires on any thread, often during a download: one refresh is queued on the
/// dispatcher at a time.
/// </summary>
public sealed partial class OnDeviceModelsViewModel : ObservableObject
{
    private readonly LocalModelStore _models;
    private readonly IAiAssistant _ai;
    private readonly IUiDispatcher _ui;
    private int _refreshQueued;

    public OnDeviceModelsViewModel(LocalModelStore models, IAiAssistant ai, IUiDispatcher ui)
    {
        _models = models;
        _ai = ai;
        _ui = ui;
        foreach (var spec in models.Catalog) Catalog.Add(new CatalogModelItem(spec));
        _models.Changed += (_, _) => QueueRefresh();
        _ai.ReadinessChanged += (_, _) => QueueRefresh();
        Refresh();
    }

    public ObservableCollection<CatalogModelItem> Catalog { get; } = [];

    public ObservableCollection<InstalledModelItem> Installed { get; } = [];

    [ObservableProperty]
    public partial bool HasInstalled { get; private set; }

    [ObservableProperty]
    public partial string StorageText { get; private set; } = "";

    [ObservableProperty]
    public partial bool IsImporting { get; private set; }

    [ObservableProperty]
    public partial string ImportText { get; private set; } = "";

    /// <summary>The last problem (import or delete failed), for an InfoBar; null when there is none.</summary>
    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(HasMessage))]
    public partial string? Message { get; private set; }

    public bool HasMessage => Message is not null;

    public void DismissMessage() => Message = null;

    public void Download(CatalogModelItem item)
    {
        if (!item.CanDownload) return;
        Message = null;
        if (item.IsFailed) _models.DismissFailure(item.Spec.Id);
        _models.Download(item.Spec);
        Refresh();
    }

    public void Cancel(CatalogModelItem item) => _models.Cancel(item.Spec.Id);

    public void Dismiss(CatalogModelItem item) => _models.DismissFailure(item.Spec.Id);

    /// <summary>Makes the model the active one and switches the AI to this PC.</summary>
    public void Use(InstalledModelItem item) => _ai.UseOnDeviceModel(item.Model.Id);

    public async Task DeleteAsync(InstalledModelItem item)
    {
        Message = null;
        bool deleted;
        try
        {
            deleted = await Task.Run(() => _models.DeleteAsync(item.Model)).ConfigureAwait(false);
        }
        catch (Exception ex)
        {
            await _ui.InvokeAsync(() => Message = $"Couldn't delete {item.Name}: {ex.Message}").ConfigureAwait(false);
            return;
        }
        await _ui.InvokeAsync(() =>
        {
            if (!deleted) Message = $"Couldn't delete {item.Name}: another app has the file open. Close it and try again.";
            Refresh();
        }).ConfigureAwait(false);
    }

    /// <summary>Copies a picked <c>.gguf</c> file into the models folder; it becomes the active model.</summary>
    public async Task ImportAsync(string path)
    {
        Message = null;
        IsImporting = true;
        try
        {
            var problem = await Task.Run(() => _models.ImportFileAsync(path)).ConfigureAwait(false);
            await _ui.InvokeAsync(() =>
            {
                Message = problem;
                if (problem is null) _ai.SelectOnDevice();
            }).ConfigureAwait(false);
        }
        catch (Exception ex)
        {
            await _ui.InvokeAsync(() => Message = $"Import failed: {ex.Message}").ConfigureAwait(false);
        }
        finally
        {
            await _ui.InvokeAsync(() =>
            {
                IsImporting = false;
                Refresh();
            }).ConfigureAwait(false);
        }
    }

    private void QueueRefresh()
    {
        if (Interlocked.Exchange(ref _refreshQueued, 1) == 0) _ui.Post(Refresh);
    }

    /// <summary>Brings the rows up to date with the store. Runs on the UI thread.</summary>
    public void Refresh()
    {
        Interlocked.Exchange(ref _refreshQueued, 0);
        var installed = _models.Installed;
        var downloads = _models.Downloads;
        var activeId = _models.ActiveModel?.Id;

        foreach (var row in Catalog)
        {
            row.Update(installed.Any(m => m.Id == row.Spec.Id), downloads.GetValueOrDefault(row.Spec.Id));
        }

        var same = Installed.Count == installed.Count && Installed.Select(i => i.Model).SequenceEqual(installed);
        if (!same)
        {
            Installed.Clear();
            foreach (var model in installed) Installed.Add(new InstalledModelItem(model, SafeSize(model)));
        }
        foreach (var row in Installed) row.SetActive(row.Model.Id == activeId);
        HasInstalled = Installed.Count > 0;

        if (_models.Import is { } import)
        {
            ImportText = import.Total > 0 ? $"Importing {import.Name}… {100.0 * import.Bytes / import.Total:0}%" : $"Importing {import.Name}…";
        }
        else
        {
            ImportText = "";
        }

        try
        {
            StorageText = $"Models use {Format.Size(_models.StorageUsed())}. {Format.Size(_models.FreeSpace())} free on this drive.";
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            StorageText = "";
        }
    }

    private long SafeSize(InstalledModel model)
    {
        try
        {
            return _models.SizeOf(model);
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            return 0;
        }
    }
}

public enum CatalogModelState { NotInstalled, Queued, Downloading, Failed, Installed }

/// <summary>A model from the catalog, with its download state.</summary>
public sealed partial class CatalogModelItem(LocalModelSpec spec) : ObservableObject
{
    public LocalModelSpec Spec { get; } = spec;
    public string Name => Spec.Name;
    public string Tagline => Spec.Tagline;
    public bool Recommended => Spec.Recommended;
    public string SizeText => Format.Size(Spec.SizeBytes);
    public string DetailText => $"Needs about {Spec.MinRamGb} GB of memory · {Spec.License}";

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(CanDownload), nameof(CanCancel), nameof(IsFailed), nameof(IsInstalled), nameof(IsBusy), nameof(StatusText), nameof(DownloadLabel))]
    public partial CatalogModelState State { get; private set; }

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(StatusText))]
    public partial double ProgressPercent { get; private set; }

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(StatusText))]
    public partial bool IsProgressIndeterminate { get; private set; } = true;

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(StatusText))]
    public partial string? Error { get; private set; }

    public bool CanDownload => State is CatalogModelState.NotInstalled or CatalogModelState.Failed;
    public bool CanCancel => State is CatalogModelState.Queued or CatalogModelState.Downloading;
    public bool IsBusy => CanCancel;
    public bool IsFailed => State == CatalogModelState.Failed;
    public bool IsInstalled => State == CatalogModelState.Installed;
    public string DownloadLabel => IsFailed ? "Retry" : "Download";

    public string StatusText => State switch
    {
        CatalogModelState.Queued => "Waiting…",
        CatalogModelState.Downloading => IsProgressIndeterminate ? "Downloading…" : $"Downloading {ProgressPercent:0}%",
        CatalogModelState.Failed => $"Download failed: {Error}",
        CatalogModelState.Installed => "Downloaded",
        _ => "",
    };

    public void Update(bool installed, ModelDownload? download)
    {
        Error = download?.State == ModelDownloadState.Failed ? download.Error ?? "unknown error" : null;
        if (download?.Fraction is { } fraction)
        {
            IsProgressIndeterminate = false;
            ProgressPercent = Math.Round(fraction * 100, 1);
        }
        else
        {
            IsProgressIndeterminate = true;
            ProgressPercent = 0;
        }
        State = download?.State switch
        {
            ModelDownloadState.Queued => CatalogModelState.Queued,
            ModelDownloadState.Running => CatalogModelState.Downloading,
            ModelDownloadState.Failed => CatalogModelState.Failed,
            _ => installed ? CatalogModelState.Installed : CatalogModelState.NotInstalled,
        };
    }
}

/// <summary>A model file on this PC.</summary>
public sealed partial class InstalledModelItem(InstalledModel model, long sizeBytes) : ObservableObject
{
    public InstalledModel Model { get; } = model;
    public string Name => Model.Name;
    public string SizeText { get; } = Format.Size(sizeBytes);

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(DetailText), nameof(CanUse))]
    public partial bool IsActive { get; private set; }

    public bool CanUse => !IsActive;

    public string DetailText => $"{SizeText} · {(IsActive ? "In use" : Model.Custom ? "Imported" : "Downloaded")}";

    internal void SetActive(bool active) => IsActive = active;
}
