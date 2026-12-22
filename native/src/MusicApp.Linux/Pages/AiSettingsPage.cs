using MusicApp.Core.Ai;
using MusicApp.Core.Settings;
using MusicApp.Linux.Ui;

namespace MusicApp.Linux.Pages;

/// <summary>
/// Settings → AI: which AI answers (Mistral, OpenRouter, a local server or a model on this computer), API keys
/// (write-only: a saved key is never shown), connection tests, model choices, local server detection, and the
/// on-device models (download with progress, cancel, retry, use, delete, import a .gguf, storage).
/// </summary>
public sealed class AiSettingsPage
{
    private sealed class ProviderRows
    {
        public required AiProvider Provider;
        public required Adw.PreferencesGroup Group;
        public required Adw.ComboRow Model;
        public required Gtk.StringList Models;
        public required Adw.ActionRow Status;
        public Adw.PasswordEntryRow? Key;
        public Adw.EntryRow? Url;
        public Gtk.Button? Forget;
        public IReadOnlyList<string> Found = [];
    }

    private sealed class CatalogRow
    {
        public required LocalModelSpec Spec;
        public required Adw.ActionRow Row;
        public required Gtk.Stack State;
        public required Gtk.ProgressBar Progress;
        public required Gtk.Label FailedLabel;
    }

    private readonly UiContext _ui;
    private readonly Adw.ToolbarView _view = Adw.ToolbarView.New();
    private readonly Adw.ComboRow _engine = Adw.ComboRow.New();
    private readonly Adw.ActionRow _readiness = Adw.ActionRow.New();
    private readonly Dictionary<AiProvider, ProviderRows> _providers = new();
    private readonly Adw.PreferencesGroup _onDevice = Adw.PreferencesGroup.New();
    private readonly Adw.PreferencesGroup _installedGroup = Adw.PreferencesGroup.New();
    private readonly List<CatalogRow> _catalog = [];
    private readonly List<Gtk.Widget> _installedRows = [];
    private readonly Adw.ActionRow _storage = Adw.ActionRow.New();
    private readonly Gtk.Button _import = Gtk.Button.NewWithLabel("Import .gguf…");
    private string _installedSignature = "";
    private bool _updating;
    private string? _shownUrl;
    private bool _modelsQueued;

    public AiSettingsPage(UiContext ui)
    {
        _ui = ui;
        var header = Adw.HeaderBar.New();
        header.SetTitleWidget(Adw.WindowTitle.New("AI", "Settings"));
        var back = Gtk.Button.NewFromIconName("go-previous-symbolic");
        back.SetTooltipText("Back to Settings");
        Accessibility.SetLabel(back, "Back to Settings");
        back.OnClicked += (_, _) => ui.Navigate("settings");
        header.PackStart(back);
        _view.AddTopBar(header);

        var page = Adw.PreferencesPage.New();
        var engineGroup = Adw.PreferencesGroup.New();
        engineGroup.SetTitle("AI");
        engineGroup.SetDescription("Powers “Name that song”, Discover and Library chat. Library chat needs Mistral, OpenRouter or a local server.");
        _engine.SetTitle("Answered by");
        _engine.SetModel(Gtk.StringList.New(AiUiModel.EngineLabels.ToArray()));
        _engine.OnNotify += (_, args) =>
        {
            if (_updating || args.Pspec.GetName() != "selected") return;
            AiUiModel.ApplyEngine(_ui.Core.Ai, (int)_engine.GetSelected());
            ShowEngine();
        };
        engineGroup.Add(_engine);
        _readiness.SetTitle("Status");
        _readiness.SetUseMarkup(false);
        engineGroup.Add(_readiness);
        page.Add(engineGroup);

        foreach (var provider in new[] { AiProvider.Mistral, AiProvider.OpenRouter, AiProvider.LocalServer })
        {
            var rows = ProviderGroup(provider);
            _providers[provider] = rows;
            page.Add(rows.Group);
        }

        BuildOnDevice();
        page.Add(_onDevice);
        page.Add(_installedGroup);
        _view.SetContent(page);

        ui.Core.Ai.ReadinessChanged += (_, _) => UiThread.Post(ShowReadiness);
        ui.Core.Settings.Changed += (_, _) => UiThread.Post(ShowEngine);
        ui.Core.Models.Changed += (_, _) => UiThread.Post(QueueModels);
        ShowEngine();
        ShowModels();
    }

    public Gtk.Widget Widget => _view;

    private ProviderRows ProviderGroup(AiProvider provider)
    {
        var group = Adw.PreferencesGroup.New();
        group.SetTitle(provider.Label());
        var models = Gtk.StringList.New([]);
        var model = Adw.ComboRow.New();
        model.SetTitle("Model");
        model.SetModel(models);
        var status = Adw.ActionRow.New();
        status.SetUseMarkup(false);
        var rows = new ProviderRows { Provider = provider, Group = group, Model = model, Models = models, Status = status };

        if (provider.NeedsApiKey())
        {
            group.SetDescription(provider == AiProvider.Mistral
                ? "Mistral's API has a free tier. Your key stays on this computer."
                : "One key for many models, some of them free. Your key stays on this computer.");
            var key = Adw.PasswordEntryRow.New();
            key.SetTitle("API key");
            key.SetShowApplyButton(true);
            key.OnApply += (_, _) =>
            {
                var text = key.GetText().Trim();
                if (text.Length == 0) return;
                _ui.Core.Ai.SetApiKey(provider, text);
                key.SetText("");
                ShowKeyStatus(rows);
                Test(rows, text);
            };
            group.Add(key);
            rows.Key = key;
            if (AiUiModel.KeyPage(provider) is { } url)
            {
                var link = Gtk.LinkButton.NewWithLabel(url, "Get a key");
                link.SetValign(Gtk.Align.Center);
                status.AddSuffix(link);
            }
            var forget = Gtk.Button.NewFromIconName("user-trash-symbolic");
            forget.AddCssClass("flat");
            forget.SetValign(Gtk.Align.Center);
            forget.SetTooltipText("Remove the saved key");
            Accessibility.SetLabel(forget, $"Remove the saved {provider.ShortName()} key");
            forget.OnClicked += (_, _) => _ui.Run(async () =>
            {
                if (!await Dialogs.ConfirmAsync(_ui.Window, $"Remove the {provider.ShortName()} key?", "You can add it again any time.", "Remove")) return;
                _ui.Core.Ai.SetApiKey(provider, null);
                ShowKeyStatus(rows);
            }, "Could not remove the key");
            status.AddSuffix(forget);
            rows.Forget = forget;
        }
        else
        {
            group.SetDescription("Ollama or LM Studio on this computer: nothing leaves it.");
            var url = Adw.EntryRow.New();
            url.SetTitle("Server address");
            url.SetShowApplyButton(true);
            url.OnApply += (_, _) =>
            {
                var text = url.GetText().Trim();
                if (text.Length == 0) return;
                _ui.Core.Settings.Update(s => s with { LocalServerUrl = text });
                Test(rows, text);
            };
            group.Add(url);
            rows.Url = url;
            var detect = Gtk.Button.NewWithLabel("Detect");
            detect.SetValign(Gtk.Align.Center);
            detect.SetTooltipText("Look for Ollama or LM Studio on this computer");
            detect.OnClicked += (_, _) => Detect(rows, detect);
            status.AddSuffix(detect);
        }

        var test = Gtk.Button.NewWithLabel("Test");
        test.SetValign(Gtk.Align.Center);
        test.SetTooltipText("Test the connection and list the models");
        test.OnClicked += (_, _) => Test(rows, null);
        status.AddSuffix(test);
        group.Add(status);

        model.OnNotify += (_, args) =>
        {
            if (_updating || args.Pspec.GetName() != "selected") return;
            if (model.GetSelectedItem() is not Gtk.StringObject item) return;
            var id = item.GetString();
            _ui.Core.Settings.Update(s => provider switch
            {
                AiProvider.Mistral => s with { MistralModel = id },
                AiProvider.OpenRouter => s with { OpenRouterModel = id },
                _ => s with { LocalServerModel = id },
            });
        };
        group.Add(model);
        return rows;
    }

    private void ShowKeyStatus(ProviderRows rows)
    {
        var name = AiSecretNames.For(rows.Provider);
        if (name is null) return;
        var stored = _ui.Core.Secrets.Get(name);
        rows.Status.SetTitle(AiUiModel.KeyStatus(stored));
        rows.Forget?.SetVisible(!string.IsNullOrWhiteSpace(stored));
    }

    /// <summary>Tests what was typed, or else what is saved.</summary>
    private void Test(ProviderRows rows, string? typed)
    {
        var provider = rows.Provider;
        var value = typed;
        if (string.IsNullOrWhiteSpace(value))
        {
            value = provider == AiProvider.LocalServer
                ? (rows.Url!.GetText().Trim() is { Length: > 0 } t ? t : _ui.Core.Settings.Current.LocalServerUrl)
                : (rows.Key!.GetText().Trim() is { Length: > 0 } k ? k : _ui.Core.Secrets.Get(AiSecretNames.For(provider)!));
        }
        if (string.IsNullOrWhiteSpace(value))
        {
            rows.Status.SetSubtitle("Add an API key first.");
            return;
        }
        rows.Status.SetSubtitle("Testing…");
        UiThread.Run(async () =>
        {
            var result = await Task.Run(() => _ui.Core.CloudAi.TestConnectionAsync(provider, value));
            rows.Status.SetSubtitle(AiUiModel.TestMessage(result));
            if (result.IsSuccess)
            {
                rows.Found = result.Value!.Models;
                ShowModelChoices(rows);
                // A provider that had no model yet takes the first one offered.
                if (Saved(rows.Provider) is null && rows.Found.Count > 0) SelectModel(rows, rows.Found[0]);
            }
        }, e => rows.Status.SetSubtitle($"Test failed: {e.Message}"));
    }

    private void Detect(ProviderRows rows, Gtk.Button button)
    {
        button.SetSensitive(false);
        rows.Status.SetSubtitle("Looking…");
        UiThread.Run(async () =>
        {
            try
            {
                var found = await Task.Run(() => _ui.Core.CloudAi.DetectLocalServerAsync());
                rows.Status.SetSubtitle(AiUiModel.DetectMessage(found));
                if (found is null) return;
                _ui.Core.Settings.Update(s => s with { LocalServerUrl = found.BaseUrl });
                rows.Found = found.Models;
                ShowModelChoices(rows);
                if (Saved(AiProvider.LocalServer) is null && found.Models.Count > 0) SelectModel(rows, found.Models[0]);
            }
            finally
            {
                button.SetSensitive(true);
            }
        }, e => rows.Status.SetSubtitle($"Detect failed: {e.Message}"));
    }

    private void SelectModel(ProviderRows rows, string id) =>
        _ui.Core.Settings.Update(s => rows.Provider switch
        {
            AiProvider.Mistral => s with { MistralModel = id },
            AiProvider.OpenRouter => s with { OpenRouterModel = id },
            _ => s with { LocalServerModel = id },
        });

    private string? Saved(AiProvider provider)
    {
        var s = _ui.Core.Settings.Current;
        var value = provider switch
        {
            AiProvider.Mistral => s.MistralModel,
            AiProvider.OpenRouter => s.OpenRouterModel,
            _ => s.LocalServerModel,
        };
        return string.IsNullOrWhiteSpace(value) ? null : value;
    }

    private void ShowModelChoices(ProviderRows rows)
    {
        var found = rows.Provider == AiProvider.Mistral && rows.Found.Count == 0 ? AiUiModel.MistralDefaults : rows.Found;
        var choices = AiUiModel.ModelChoices(Saved(rows.Provider), found);
        var current = Enumerable.Range(0, (int)rows.Models.GetNItems()).Select(i => rows.Models.GetString((uint)i)).ToList();
        _updating = true;
        try
        {
            if (!current.SequenceEqual(choices)) rows.Models.Splice(0, (uint)current.Count, choices.ToArray());
            rows.Model.SetSensitive(choices.Count > 0);
            rows.Model.SetSubtitle(choices.Count == 0 ? "Test the connection to list the models" : "");
            if (Saved(rows.Provider) is { } saved && choices.ToList().IndexOf(saved) is var i and >= 0) rows.Model.SetSelected((uint)i);
        }
        finally
        {
            _updating = false;
        }
    }

    private void ShowEngine()
    {
        var settings = _ui.Core.Settings.Current;
        var index = AiUiModel.EngineIndex(settings);
        _updating = true;
        try
        {
            if (_engine.GetSelected() != (uint)index) _engine.SetSelected((uint)index);
            foreach (var rows in _providers.Values)
            {
                rows.Group.SetVisible(settings.AiEngine == AiEngine.Cloud && settings.AiProvider == rows.Provider);
                // The address follows settings (Detect changes it) unless the user is typing a new one.
                if (rows.Url is not null && (rows.Url.GetText().Length == 0 || rows.Url.GetText() == _shownUrl))
                {
                    _shownUrl = settings.LocalServerUrl;
                    rows.Url.SetText(settings.LocalServerUrl);
                }
            }
            _onDevice.SetVisible(settings.AiEngine == AiEngine.OnDevice);
            _installedGroup.SetVisible(settings.AiEngine == AiEngine.OnDevice);
        }
        finally
        {
            _updating = false;
        }
        foreach (var rows in _providers.Values)
        {
            ShowKeyStatus(rows);
            ShowModelChoices(rows);
        }
        if (_providers[AiProvider.LocalServer].Status.GetTitle() is null or "")
            _providers[AiProvider.LocalServer].Status.SetTitle("Connection");
        ShowReadiness();
        ShowModels();
    }

    private void ShowReadiness()
    {
        var readiness = _ui.Core.Ai.Readiness();
        if (AiUiModel.Problem(readiness) is { } p)
        {
            _readiness.SetSubtitle(readiness.Kind == AiReadinessKind.MissingModel
                ? "Not ready: download or import a model below"
                : readiness.Provider == AiProvider.LocalServer
                    ? "Not ready: detect the server or pick a model below"
                    : "Not ready: add an API key below");
            _readiness.RemoveCssClass("success");
        }
        else
        {
            var who = readiness.Engine == AiEngine.OnDevice
                ? readiness.ModelName ?? "a model on this computer"
                : readiness.Provider?.ShortName() ?? "the cloud";
            _readiness.SetSubtitle($"Ready: answered by {who}");
        }
    }

    private void BuildOnDevice()
    {
        _onDevice.SetTitle("Models on this computer");
        _onDevice.SetDescription("Runs offline with llama.cpp. Bigger models answer better but need more memory.");
        foreach (var spec in _ui.Core.Models.Catalog)
        {
            var row = Adw.ActionRow.New();
            row.SetUseMarkup(false);
            row.SetTitle(spec.Recommended ? $"{spec.Name} (recommended)" : spec.Name);
            row.SetSubtitle($"{spec.Tagline}\n{AiUiModel.CatalogSubtitle(spec)}");
            row.SetSubtitleLines(3);

            var download = Gtk.Button.NewWithLabel("Download");
            download.SetValign(Gtk.Align.Center);
            download.SetHalign(Gtk.Align.End);
            download.OnClicked += (_, _) => _ui.Core.Models.Download(spec);

            var progress = Gtk.ProgressBar.New();
            progress.SetValign(Gtk.Align.Center);
            progress.SetShowText(true);
            progress.SetSizeRequest(160, -1);
            var cancel = Gtk.Button.NewFromIconName("process-stop-symbolic");
            cancel.AddCssClass("flat");
            cancel.SetValign(Gtk.Align.Center);
            cancel.SetTooltipText("Cancel download");
            Accessibility.SetLabel(cancel, $"Cancel downloading {spec.Name}");
            cancel.OnClicked += (_, _) => _ui.Core.Models.Cancel(spec.Id);
            var downloading = Gtk.Box.New(Gtk.Orientation.Horizontal, 6);
            downloading.Append(progress);
            downloading.Append(cancel);

            var failedLabel = Gtk.Label.New(null);
            failedLabel.AddCssClass("error");
            failedLabel.SetEllipsize(Pango.EllipsizeMode.End);
            failedLabel.SetMaxWidthChars(24);
            var retry = Gtk.Button.NewWithLabel("Retry");
            retry.SetValign(Gtk.Align.Center);
            retry.OnClicked += (_, _) => { _ui.Core.Models.DismissFailure(spec.Id); _ui.Core.Models.Download(spec); };
            var dismiss = Gtk.Button.NewFromIconName("window-close-symbolic");
            dismiss.AddCssClass("flat");
            dismiss.SetValign(Gtk.Align.Center);
            dismiss.SetTooltipText("Dismiss");
            dismiss.OnClicked += (_, _) => _ui.Core.Models.DismissFailure(spec.Id);
            var failed = Gtk.Box.New(Gtk.Orientation.Horizontal, 6);
            failed.Append(failedLabel);
            failed.Append(retry);
            failed.Append(dismiss);

            var use = Gtk.Button.NewWithLabel("Use");
            use.SetValign(Gtk.Align.Center);
            use.AddCssClass("suggested-action");
            use.OnClicked += (_, _) => _ui.Core.Ai.UseOnDeviceModel(spec.Id);
            var installed = Gtk.Box.New(Gtk.Orientation.Horizontal, 6);
            installed.Append(use);
            installed.Append(DeleteButton(spec.Id, spec.Name));

            var inUseLabel = Gtk.Label.New("In use");
            inUseLabel.AddCssClass("success");
            var inUse = Gtk.Box.New(Gtk.Orientation.Horizontal, 6);
            inUse.Append(inUseLabel);
            inUse.Append(DeleteButton(spec.Id, spec.Name));

            var state = Gtk.Stack.New();
            state.AddNamed(download, nameof(CatalogModelState.Kind.NotInstalled));
            state.AddNamed(downloading, nameof(CatalogModelState.Kind.Downloading));
            state.AddNamed(failed, nameof(CatalogModelState.Kind.Failed));
            state.AddNamed(installed, nameof(CatalogModelState.Kind.Installed));
            state.AddNamed(inUse, nameof(CatalogModelState.Kind.InUse));
            row.AddSuffix(state);
            _onDevice.Add(row);
            _catalog.Add(new CatalogRow { Spec = spec, Row = row, State = state, Progress = progress, FailedLabel = failedLabel });
        }

        _installedGroup.SetTitle("Your own models");
        _installedGroup.SetDescription("Any instruct model in GGUF format works; small Q4 files run best.");
        _import.SetValign(Gtk.Align.Center);
        _import.OnClicked += (_, _) => Import();
        _installedGroup.SetHeaderSuffix(_import);
        _storage.SetTitle("Storage");
        _storage.SetUseMarkup(false);
        var open = Gtk.Button.NewWithLabel("Open folder");
        open.SetValign(Gtk.Align.Center);
        open.OnClicked += (_, _) => _ui.Run(() =>
        {
            System.IO.Directory.CreateDirectory(_ui.Core.Models.Directory);
            return Dialogs.OpenFolderAsync(_ui.Window, _ui.Core.Models.Directory);
        }, "Could not open the folder");
        _storage.AddSuffix(open);
        _installedGroup.Add(_storage);
    }

    private Gtk.Button DeleteButton(string id, string name)
    {
        var delete = Gtk.Button.NewFromIconName("user-trash-symbolic");
        delete.AddCssClass("flat");
        delete.SetValign(Gtk.Align.Center);
        delete.SetTooltipText("Delete");
        Accessibility.SetLabel(delete, $"Delete {name}");
        delete.OnClicked += (_, _) => _ui.Run(async () =>
        {
            var model = _ui.Core.Models.Installed.FirstOrDefault(m => m.Id == id);
            if (model is null) return;
            if (!await Dialogs.ConfirmAsync(_ui.Window, $"Delete {model.Name}?", $"Frees {ModelFiles.FormatBytes(_ui.Core.Models.SizeOf(model))}. You can download it again later.", "Delete")) return;
            if (!await Task.Run(() => _ui.Core.Models.DeleteAsync(model)))
                _ui.Toast($"Could not delete {model.Name}: another program has the file open.");
        }, "Could not delete the model");
        return delete;
    }

    private void Import()
    {
        var dialog = Gtk.FileDialog.New();
        dialog.SetTitle("Import a GGUF model");
        var filter = Gtk.FileFilter.New();
        filter.SetName("GGUF models");
        filter.AddPattern("*.gguf");
        filter.AddPattern("*.GGUF");
        var filters = Gio.ListStore.New(Gtk.FileFilter.GetGType());
        filters.Append(filter);
        dialog.SetFilters(filters);
        _ui.Run(async () =>
        {
            Gio.File? file;
            try
            {
                file = await dialog.OpenAsync(_ui.Window);
            }
            catch (GLib.GException)
            {
                return; // cancelled
            }
            if (file?.GetPath() is not { } path) return;
            var problem = await Task.Run(() => _ui.Core.Models.ImportFileAsync(path));
            if (problem is not null) _ui.Toast(problem);
            else _ui.Toast($"{Path.GetFileNameWithoutExtension(path)} is ready to use");
        }, "Could not import the model");
    }

    /// <summary>Download progress arrives many times a second: one refresh per main-loop turn.</summary>
    private void QueueModels()
    {
        if (_modelsQueued) return;
        _modelsQueued = true;
        UiThread.Post(() =>
        {
            _modelsQueued = false;
            ShowModels();
        });
    }

    private void ShowModels()
    {
        var store = _ui.Core.Models;
        var installed = store.Installed;
        var downloads = store.Downloads;
        var active = store.ActiveModel;
        foreach (var row in _catalog)
        {
            var state = AiUiModel.CatalogState(row.Spec, installed, downloads, active);
            row.State.SetVisibleChildName(state.State.ToString());
            if (state.State == CatalogModelState.Kind.Downloading)
            {
                if (state.Fraction is { } f) row.Progress.SetFraction(f);
                else row.Progress.Pulse();
                row.Progress.SetText(state.Detail);
            }
            else if (state.State == CatalogModelState.Kind.Failed)
            {
                row.FailedLabel.SetText(state.Detail ?? "");
                row.FailedLabel.SetTooltipText(state.Detail);
            }
        }

        var custom = installed.Where(m => m.Custom).ToList();
        var signature = string.Join("|", custom.Select(m => m.Id)) + "#" + active?.Id + "#" + store.Import?.Name;
        if (signature != _installedSignature)
        {
            _installedSignature = signature;
            foreach (var w in _installedRows) _installedGroup.Remove(w);
            _installedRows.Clear();
            foreach (var model in custom)
            {
                var row = Adw.ActionRow.New();
                row.SetUseMarkup(false);
                row.SetTitle(model.Name);
                row.SetSubtitle(ModelFiles.FormatBytes(store.SizeOf(model)));
                if (active?.Id == model.Id)
                {
                    var inUse = Gtk.Label.New("In use");
                    inUse.AddCssClass("success");
                    row.AddSuffix(inUse);
                }
                else
                {
                    var use = Gtk.Button.NewWithLabel("Use");
                    use.SetValign(Gtk.Align.Center);
                    use.AddCssClass("suggested-action");
                    var id = model.Id;
                    use.OnClicked += (_, _) => _ui.Core.Ai.UseOnDeviceModel(id);
                    row.AddSuffix(use);
                }
                row.AddSuffix(DeleteButton(model.Id, model.Name));
                _installedGroup.Add(row);
                _installedRows.Add(row);
            }
        }
        _import.SetSensitive(store.Import is null);
        var importing = store.Import is { } imp ? $" · importing {imp.Name} ({(imp.Total > 0 ? imp.Bytes * 100 / imp.Total : 0)}%)" : "";
        _storage.SetSubtitle(AiUiModel.StorageLine(store.StorageUsed(), store.FreeSpace()) + importing);
    }
}
