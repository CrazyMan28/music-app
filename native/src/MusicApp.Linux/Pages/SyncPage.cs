using MusicApp.Core.Sync;
using MusicApp.Core.Sync.Engine;
using MusicApp.Linux.Ui;

namespace MusicApp.Linux.Pages;

/// <summary>
/// Phone sync: host sync on this computer (pairing code as a QR code and link, addresses, paired devices) or pair
/// with a hub from its link; once paired, the hub, how the last sync went, Sync now, auto-sync and Disconnect.
/// <see cref="ISyncService.Changed"/> arrives on a background thread and is marshalled to the main loop.
/// </summary>
public sealed class SyncPage
{
    private const int QrSize = 240;

    private readonly UiContext _ui;
    private readonly ISyncService _sync;
    private readonly Adw.ToolbarView _view = Adw.ToolbarView.New();
    private readonly Gtk.Stack _stack = Gtk.Stack.New();
    private readonly Adw.StatusPage _unavailable = Adw.StatusPage.New();

    // Connected
    private readonly Adw.PreferencesGroup _statusGroup = Adw.PreferencesGroup.New();
    private readonly Adw.ActionRow _hubRow = Adw.ActionRow.New();
    private readonly Gtk.Label _badge = Gtk.Label.New(null);
    private readonly Gtk.Spinner _running = Gtk.Spinner.New();
    private readonly Adw.ActionRow _statusRow = Adw.ActionRow.New();
    private readonly Adw.ActionRow _problemRow = Adw.ActionRow.New();
    private readonly Adw.ActionRow _clockRow = Adw.ActionRow.New();
    private readonly Adw.ActionRow _waitingRow = Adw.ActionRow.New();
    private readonly Gtk.Button _syncNow = Gtk.Button.NewWithLabel("Sync now");
    private readonly Gtk.Button _disconnect = Gtk.Button.NewWithLabel("Disconnect");
    private readonly Adw.SwitchRow _autoSync = Adw.SwitchRow.New();

    // Hosting
    private readonly Adw.PreferencesGroup _hostGroup = Adw.PreferencesGroup.New();
    private readonly Adw.SwitchRow _hosting = Adw.SwitchRow.New();
    private readonly Adw.ActionRow _hostError = Adw.ActionRow.New();
    private readonly Adw.ActionRow _addresses = Adw.ActionRow.New();
    private readonly Adw.ActionRow _codeRow = Adw.ActionRow.New();
    private readonly Gtk.Button _showCode = Gtk.Button.NewWithLabel("Show pairing code");
    private readonly Gtk.Box _codeBox = Gtk.Box.New(Gtk.Orientation.Vertical, 8);
    private readonly Gtk.DrawingArea _qr = Gtk.DrawingArea.New();
    private readonly SingleFlight _refreshing = new();
    private (int Side, IReadOnlyList<(int X, int Y, int W, int H)> Runs) _qrRuns;
    private readonly Gtk.Label _link = Gtk.Label.New(null);
    private readonly Gtk.Label _expires = Gtk.Label.New(null);
    private readonly Adw.PreferencesGroup _devicesGroup = Adw.PreferencesGroup.New();
    private readonly List<Gtk.Widget> _deviceRows = [];

    // Pairing with a hub
    private readonly Adw.PreferencesGroup _pairGroup = Adw.PreferencesGroup.New();
    private readonly Adw.EntryRow _linkEntry = Adw.EntryRow.New();
    private readonly Gtk.Button _connect = Gtk.Button.NewWithLabel("Connect");
    private readonly Adw.ActionRow _pairError = Adw.ActionRow.New();

    private SyncStatus _status;
    private string? _shownToken;
    private string _devicesSignature = "";
    private string? _lastJustPaired;
    private bool _updating;
    private bool _pairing;
    private uint _timer;

    public SyncPage(UiContext ui)
    {
        _ui = ui;
        _sync = ui.Core.Sync;
        _status = _sync.Status;
        var header = Adw.HeaderBar.New();
        header.SetTitleWidget(Adw.WindowTitle.New("Phone sync", "Your devices, your server"));
        _view.AddTopBar(header);

        var page = Adw.PreferencesPage.New();
        var intro = Adw.PreferencesGroup.New();
        intro.SetDescription("Songs, playlists, likes, labels, AI chats and appearance sync between your devices. " +
                             "API keys never leave the device they were typed on.");
        page.Add(intro);
        BuildStatus();
        page.Add(_statusGroup);
        BuildHost();
        page.Add(_hostGroup);
        page.Add(_devicesGroup);
        BuildPair();
        page.Add(_pairGroup);

        _unavailable.SetIconName("dialog-warning-symbolic");
        _unavailable.SetTitle("Sync is off");
        _stack.AddNamed(page, "sync");
        _stack.AddNamed(_unavailable, "unavailable");
        _view.SetContent(_stack);

        _sync.Changed += (_, status) => UiThread.Post(() => Show(status));
        // Poll the host (codes used or expiring, devices) and keep "5 min ago" moving, only while on screen.
        _view.OnMap += (_, _) => StartTimer();
        _view.OnUnmap += (_, _) => StopTimer();
        Show(_status);
    }

    public Gtk.Widget Widget => _view;

    private void BuildStatus()
    {
        _statusGroup.SetTitle("Connected to");
        _hubRow.SetUseMarkup(false);
        _badge.SetValign(Gtk.Align.Center);
        _badge.AddCssClass("caption-heading");
        _hubRow.AddSuffix(_running);
        _hubRow.AddSuffix(_badge);
        _statusGroup.Add(_hubRow);

        _statusRow.SetUseMarkup(false);
        _syncNow.SetValign(Gtk.Align.Center);
        _syncNow.AddCssClass("suggested-action");
        _syncNow.OnClicked += (_, _) => _sync.SyncNow();
        _statusRow.AddSuffix(_syncNow);
        _statusGroup.Add(_statusRow);

        foreach (var row in new[] { _problemRow, _clockRow, _waitingRow })
        {
            row.SetUseMarkup(false);
            row.SetSubtitleLines(4);
            _statusGroup.Add(row);
        }
        _problemRow.AddPrefix(Gtk.Image.NewFromIconName("dialog-warning-symbolic"));
        _clockRow.SetTitle("This device's clock is off");
        _clockRow.AddPrefix(Gtk.Image.NewFromIconName("alarm-symbolic"));
        _waitingRow.SetTitle("Audio still to come");
        _waitingRow.AddPrefix(Gtk.Image.NewFromIconName("folder-download-symbolic"));

        _autoSync.SetTitle("Sync automatically");
        _autoSync.SetSubtitle("Shortly after something changes, and every few minutes");
        _autoSync.OnNotify += (_, args) =>
        {
            if (_updating || args.Pspec.GetName() != "active") return;
            _sync.SetAutoSync(_autoSync.GetActive());
        };
        _statusGroup.Add(_autoSync);

        _disconnect.AddCssClass("destructive-action");
        _disconnect.SetValign(Gtk.Align.Center);
        _disconnect.OnClicked += (_, _) => Disconnect();
        _statusGroup.SetHeaderSuffix(_disconnect);
    }

    private void BuildHost()
    {
        _hostGroup.SetTitle("This computer as the hub");
        _hostGroup.SetDescription("Your phone and other computers connect to this one. It syncs while MusicApp is open here.");
        _hosting.SetTitle("Host sync on this computer");
        _hosting.OnNotify += (_, args) =>
        {
            if (_updating || args.Pspec.GetName() != "active") return;
            var on = _hosting.GetActive();
            _ui.Run(() => Task.Run(() => _sync.SetHostingAsync(on)), on ? "Could not start hosting" : "Could not stop hosting");
        };
        _hostGroup.Add(_hosting);

        _hostError.SetUseMarkup(false);
        _hostError.SetSubtitleLines(4);
        _hostError.AddCssClass("error");
        _hostGroup.Add(_hostError);

        _addresses.SetTitle("Reachable at");
        _addresses.SetUseMarkup(false);
        _addresses.SetSubtitleSelectable(true);
        _addresses.SetSubtitleLines(6);
        _hostGroup.Add(_addresses);

        _codeRow.SetTitle("Pairing code");
        _codeRow.SetSubtitle("Each code works once and expires after ten minutes.");
        _showCode.SetValign(Gtk.Align.Center);
        _showCode.OnClicked += (_, _) => _ui.Run(() => Task.Run(_sync.ShowPairingCodeAsync), "Could not make a pairing code");
        _codeRow.AddSuffix(_showCode);
        _hostGroup.Add(_codeRow);

        // The code: a crisp QR (whole pixels per module, drawn as rectangles without antialiasing, so it stays
        // sharp on a HiDPI screen too) and the link for paste-only devices.
        _qr.SetHalign(Gtk.Align.Center);
        _qr.SetDrawFunc((_, cr, _, _) =>
        {
            var (side, runs) = _qrRuns;
            if (side == 0) return;
            cr.Antialias = Cairo.Antialias.None;
            cr.SetSourceRgb(1, 1, 1);
            cr.Rectangle(0, 0, side, side);
            cr.Fill();
            cr.SetSourceRgb(0, 0, 0);
            foreach (var (x, y, w, h) in runs) cr.Rectangle(x, y, w, h);
            cr.Fill();
        });
        Accessibility.SetLabel(_qr, "Pairing QR code");
        _link.SetSelectable(true);
        _link.SetWrap(true);
        _link.SetWrapMode(Pango.WrapMode.Char);
        _link.SetXalign(0);
        _link.AddCssClass("monospace");
        _link.AddCssClass("caption");
        var copy = Gtk.Button.NewFromIconName("edit-copy-symbolic");
        copy.SetValign(Gtk.Align.Center);
        copy.SetTooltipText("Copy the pairing link");
        Accessibility.SetLabel(copy, "Copy the pairing link");
        copy.OnClicked += (_, _) =>
        {
            if (_status.Host.Offer is not { } offer) return;
            _view.GetClipboard().SetText(offer.Link);
            _ui.Toast("Pairing link copied");
        };
        var linkLine = Gtk.Box.New(Gtk.Orientation.Horizontal, 6);
        _link.SetHexpand(true);
        linkLine.Append(_link);
        linkLine.Append(copy);
        _expires.AddCssClass("dim-label");
        _expires.AddCssClass("caption");
        var hide = Gtk.Button.NewWithLabel("Hide code");
        hide.SetHalign(Gtk.Align.Center);
        hide.OnClicked += (_, _) => _ui.Run(() => Task.Run(_sync.HidePairingCodeAsync), "Could not withdraw the code");
        var scan = Gtk.Label.New("On your phone: Settings → Sync → Scan QR code, or paste the link.");
        scan.SetWrap(true);
        scan.AddCssClass("dim-label");
        _codeBox.Append(scan);
        _codeBox.Append(_qr);
        _codeBox.Append(linkLine);
        _codeBox.Append(_expires);
        _codeBox.Append(hide);
        _codeBox.SetMarginTop(12);
        _codeBox.SetMarginBottom(12);
        _codeBox.SetMarginStart(12);
        _codeBox.SetMarginEnd(12);
        var codeRow = Adw.PreferencesRow.New();
        codeRow.SetActivatable(false);
        codeRow.SetChild(_codeBox);
        _hostGroup.Add(codeRow);
        _codeBox.SetVisible(false);
        _codeParent = codeRow;

        _devicesGroup.SetTitle("Paired devices");
    }

    private Gtk.Widget? _codeParent;

    private void BuildPair()
    {
        _pairGroup.SetTitle("Connect to a computer or relay");
        _pairGroup.SetDescription("On the computer that hosts sync (or the relay on your server) show its pairing code. " +
                                  "Paste the pairing link below. Each code works once and expires after ten minutes.");
        _linkEntry.SetTitle("Pairing link");
        _linkEntry.OnEntryActivated += (_, _) => Pair();
        _connect.SetValign(Gtk.Align.Center);
        _connect.AddCssClass("suggested-action");
        _connect.OnClicked += (_, _) => Pair();
        _linkEntry.AddSuffix(_connect);
        _pairGroup.Add(_linkEntry);
        _pairError.SetUseMarkup(false);
        _pairError.SetSubtitleLines(4);
        _pairError.AddCssClass("error");
        _pairError.SetTitle("Couldn't connect");
        _pairError.SetVisible(false);
        _pairGroup.Add(_pairError);
    }

    private void Pair()
    {
        var text = _linkEntry.GetText().Trim();
        if (text.Length == 0 || _pairing) return;
        _pairing = true;
        _connect.SetSensitive(false);
        _connect.SetLabel("Connecting…");
        _pairError.SetVisible(false);
        UiThread.Run(async () =>
        {
            try
            {
                var result = await Task.Run(() => _sync.PairAsync(text));
                if (result is PairResult.Failure failure)
                {
                    _pairError.SetSubtitle(failure.Message);
                    _pairError.SetVisible(true);
                }
                else
                {
                    _linkEntry.SetText("");
                    _ui.Toast("Connected. Syncing now");
                }
            }
            finally
            {
                _pairing = false;
                _connect.SetSensitive(true);
                _connect.SetLabel("Connect");
            }
        }, e =>
        {
            _pairError.SetSubtitle(e.Message);
            _pairError.SetVisible(true);
        });
    }

    private void Disconnect()
    {
        var name = _status.Hub?.Name ?? "the hub";
        _ui.Run(async () =>
        {
            if (!await Dialogs.ConfirmAsync(_ui.Window, $"Disconnect from {name}?",
                    "Your library stays on this computer: songs, playlists and likes. " +
                    "It just stops syncing, and you can connect again at any time.", "Disconnect")) return;
            await Task.Run(() => _sync.UnpairAsync());
        }, "Could not disconnect");
    }

    private void Revoke(PairedDevice device) =>
        _ui.Run(async () =>
        {
            if (!await Dialogs.ConfirmAsync(_ui.Window, $"Remove {device.Name}?",
                    "It stops syncing with this computer. Its library stays as it is, and it can pair again with a new code.", "Remove")) return;
            await Task.Run(() => _sync.RevokeDeviceAsync(device.Id));
        }, "Could not remove the device");

    private void StartTimer()
    {
        if (_timer != 0) return;
        Refresh();
        _timer = UiThread.Every(3000, () =>
        {
            Refresh();
            return true;
        });
    }

    private void StopTimer()
    {
        if (_timer == 0) return;
        GLib.Functions.SourceRemove(_timer);
        _timer = 0;
    }

    private void Refresh()
    {
        // Every 3 s; a slow answer is not asked again before it comes.
        if (_status.Host.Running)
            _ui.Run(() => _refreshing.TryStart(() => Task.Run(_sync.RefreshHostAsync)) ?? Task.CompletedTask, "Could not read the paired devices");
        Show(_sync.Status);
    }

    private void Show(SyncStatus status)
    {
        _status = status;
        if (!status.Available)
        {
            _unavailable.SetDescription(status.UnavailableReason ?? "Sync is not available.");
            _stack.SetVisibleChildName("unavailable");
            return;
        }
        _stack.SetVisibleChildName("sync");
        var now = DateTimeOffset.UtcNow.ToUnixTimeMilliseconds();
        var hub = status.Hub;

        _updating = true;
        try
        {
            // Paired with a hub
            _statusGroup.SetVisible(hub is not null);
            if (hub is not null)
            {
                _hubRow.SetTitle(hub.Name);
                _hubRow.SetSubtitle(SyncUiModel.HubDescription(hub));
                _running.SetVisible(status.Running);
                _running.SetSpinning(status.Running);
                var badge = SyncUiModel.Badge(status);
                _badge.SetVisible(badge is not null);
                _badge.SetText(badge ?? "");
                _badge.RemoveCssClass("warning");
                _badge.RemoveCssClass("success");
                _badge.AddCssClass(badge == "Needs attention" ? "warning" : "success");
                _statusRow.SetTitle(SyncUiModel.StatusLine(status, now));
                _syncNow.SetSensitive(!status.Running);
                _syncNow.SetLabel(status.Running ? "Syncing…" : "Sync now");
                var problem = SyncUiModel.Problem(status);
                _problemRow.SetVisible(problem is not null);
                _problemRow.SetTitle(problem?.Title ?? "Needs attention");
                _problemRow.SetSubtitle(problem?.Text ?? "");
                var clock = SyncUiModel.ClockWarning(status);
                _clockRow.SetVisible(clock is not null);
                _clockRow.SetSubtitle(clock ?? "");
                var waiting = SyncUiModel.WaitingForAudio(status.WaitingForAudio);
                _waitingRow.SetVisible(waiting is not null);
                _waitingRow.SetSubtitle(waiting ?? "");
                if (_autoSync.GetActive() != status.AutoSync) _autoSync.SetActive(status.AutoSync);
                // The host is "disconnected" by switching hosting off.
                _disconnect.SetVisible(!hub.IsThisComputer);
            }

            // Hosting: offered when not paired elsewhere
            var host = status.Host;
            _hostGroup.SetVisible(hub is null || hub.IsThisComputer);
            if (_hosting.GetActive() != host.Enabled) _hosting.SetActive(host.Enabled);
            _hosting.SetSensitive(!host.Busy);
            _hosting.SetSubtitle(host.Busy ? (host.Enabled ? "Starting…" : "Stopping…")
                : host.Running ? "Your phone and other computers can pair with this one" : "Off");
            _hostError.SetVisible(host.Error is not null);
            _hostError.SetTitle("Hosting didn't start");
            _hostError.SetSubtitle(host.Error ?? "");
            _addresses.SetVisible(host.Running);
            _addresses.SetSubtitle(host.Addresses.Count > 0
                ? string.Join("\n", host.Addresses)
                : host.Port is { } port ? $"Port {port} (no network address found)" : "No network address found");
            _codeRow.SetVisible(host.Running);
            _showCode.SetLabel(host.Offer is null ? "Show pairing code" : "New code");
            ShowOffer(host.Offer, now);
            ShowDevices(host, now);
            if (host.JustPaired is { } paired && paired != _lastJustPaired) _ui.Toast($"{paired} is paired");
            _lastJustPaired = host.JustPaired;

            // Pairing with another hub: only when not paired
            _pairGroup.SetVisible(hub is null && !host.Enabled);
        }
        finally
        {
            _updating = false;
        }
    }

    private void ShowOffer(PairingOffer? offer, long now)
    {
        _codeParent?.SetVisible(offer is not null && _status.Host.Running);
        _codeBox.SetVisible(offer is not null);
        if (offer is null)
        {
            _shownToken = null;
            return;
        }
        _expires.SetText(SyncUiModel.Expires(offer.ExpiresAt, now));
        if (offer.Token == _shownToken) return;
        _shownToken = offer.Token;
        var scale = SyncUiModel.QrScale(offer.Qr, QrSize);
        _qrRuns = SyncUiModel.QrRuns(offer.Qr, scale, quietZone: 4);
        _qr.SetContentWidth(_qrRuns.Side);
        _qr.SetContentHeight(_qrRuns.Side);
        _qr.QueueDraw();
        _link.SetText(offer.Link);
    }

    private void ShowDevices(HostState host, long now)
    {
        var devices = host.Running ? host.Devices : [];
        var signature = string.Join("|", devices.Select(d => $"{d.Id}:{d.Name}:{SyncUiModel.DeviceSubtitle(d, now)}"));
        _devicesGroup.SetVisible(devices.Count > 0);
        if (signature == _devicesSignature) return;
        _devicesSignature = signature;
        foreach (var row in _deviceRows) _devicesGroup.Remove(row);
        _deviceRows.Clear();
        foreach (var device in devices)
        {
            var row = Adw.ActionRow.New();
            row.SetUseMarkup(false);
            row.SetTitle(device.Name);
            row.SetSubtitle(SyncUiModel.DeviceSubtitle(device, now));
            row.AddPrefix(Gtk.Image.NewFromIconName(SyncUiModel.DeviceIcon(device)));
            if (!device.IsThisComputer)
            {
                var revoke = Gtk.Button.NewWithLabel("Remove");
                revoke.SetValign(Gtk.Align.Center);
                revoke.AddCssClass("flat");
                Accessibility.SetLabel(revoke, $"Remove {device.Name}");
                var d = device;
                revoke.OnClicked += (_, _) => Revoke(d);
                row.AddSuffix(revoke);
            }
            _devicesGroup.Add(row);
            _deviceRows.Add(row);
        }
    }
}
