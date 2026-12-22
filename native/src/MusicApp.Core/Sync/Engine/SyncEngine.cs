using System.Globalization;
using System.Text.Json.Nodes;
using MusicApp.Core.Library;
using MusicApp.Core.Sync.Client;

namespace MusicApp.Core.Sync.Engine;

/// <summary>What the coordinator needs from the engine; a seam so scheduling can be tested without a hub.</summary>
public interface ISyncRunner
{
    bool IsConnected { get; }
    Task<SyncOutcome> RunOnceAsync(CancellationToken ct = default);
}

/// <summary>How a computer that hosts the hub becomes a client of it; a seam so the host can be tested without a database.</summary>
public interface ISyncConnectionManager
{
    HubConnection? Connection { get; }
    Task AdoptAsync(HubConnection connection, CancellationToken ct = default);
    Task DisconnectAsync(bool tellHub = true, CancellationToken ct = default);
}

/// <summary>
/// Implemented by the engine of a computer that hosts the hub in its own music folder: the hub's final
/// move of an uploaded file runs through here, so the computer records the new file as synced instead of
/// later mistaking it for an edit of its own.
/// </summary>
public interface IHubFileGuard
{
    Task<Hub.PutResult> CommitHubFileAsync(string name, Func<Hub.PutResult> commit, CancellationToken ct = default);
}

/// <summary>Replaceable parts of <see cref="SyncEngine"/>.</summary>
public sealed record SyncEngineOptions
{
    /// <summary>Epoch milliseconds; defaults to the system clock.</summary>
    public Func<long>? Now { get; init; }

    /// <summary>How the engine talks to a hub address (base URL, pinned fingerprint, device token or null).</summary>
    public Func<string, string, string?, HubApi>? ApiFactory { get; init; }

    /// <summary>How long an address may take to answer before the next is preferred.</summary>
    public TimeSpan? ProbeTimeout { get; init; }
}

/// <summary>
/// Keeps this device's library in step with its hub (SyncEngine.kt): songs and their audio,
/// playlists, liked songs, labels, AI chats and the non-secret preferences, over the same database
/// and bookkeeping tables as the old app, so a device paired by the old app carries on.
/// A pass goes: detect local changes, pull and apply, retry what could not be applied, detect again,
/// push (a song's audio before its record). Passes never overlap; a failure part-way is safe to repeat.
/// </summary>
public sealed class SyncEngine : ISyncRunner, ISyncConnectionManager, IHubFileGuard, IDisposable
{
    private const string MetaDbEpoch = "dbEpoch";
    private const string MetaClockFloor = "hlcFloor";
    private const int PageSize = 500;
    private const int PushBatch = 200;

    /// <summary>Marks a record this version cannot use, so it is neither retried nor mistaken for a local delete.</summary>
    private const string Ignored = "ignored";

    private readonly SqliteLibraryStore _library;
    private readonly ISyncCredentialStore _credentials;
    private readonly Func<long> _now;
    private readonly Func<string, string, string?, HubApi> _apiFactory;
    private readonly TimeSpan _probeTimeout;
    private readonly RecordMapper _mapper;
    private readonly BlobIndex _index;
    private readonly BlobTransfer _blobs;
    private readonly RecordApplier _applier;
    private readonly SemaphoreSlim _mutex = new(1, 1);
    private readonly Lock _stateLock = new();
    private SyncState _state = new();
    private int _disposed;

    public SyncEngine(SqliteLibraryStore library, ISyncCredentialStore credentials, ISyncedPreferences preferences, string musicDirectory, SyncEngineOptions? options = null)
    {
        options ??= new SyncEngineOptions();
        _library = library;
        _credentials = credentials;
        _now = options.Now ?? (() => DateTimeOffset.UtcNow.ToUnixTimeMilliseconds());
        _apiFactory = options.ApiFactory ?? ((url, fingerprint, token) => new HubApi(url, fingerprint, token));
        _probeTimeout = options.ProbeTimeout ?? TimeSpan.FromMilliseconds(2_500);
        _mapper = new RecordMapper(preferences, _now);
        _index = new BlobIndex(library);
        _blobs = new BlobTransfer(_index, musicDirectory);
        _applier = new RecordApplier(library, _mapper, preferences, musicDirectory, _index, _now);
    }

    public event EventHandler<SyncState>? StateChanged;

    /// <summary>Raised when pairing, disconnecting or adopting changes the hub (null: none).</summary>
    public event EventHandler<HubConnection?>? ConnectionChanged;

    /// <summary>Raised after a pass that wrote or removed chats or their messages from other devices.</summary>
    public event EventHandler? ChatsArrived;

    public SyncState State
    {
        get { lock (_stateLock) return _state; }
    }

    public HubConnection? Connection => HubConnection.FromJson(_credentials.ConnectionJson);

    public bool IsConnected => Connection != null;

    /// <summary>Test seam: runs between the pull and the push of a pass.</summary>
    internal Func<Task>? BeforePush { get; set; }

    // ---- connection --------------------------------------------------------------------------------

    /// <summary>Uses <paramref name="connection"/> without pairing over the network (the computer hosting the hub).</summary>
    public async Task AdoptAsync(HubConnection connection, CancellationToken ct = default)
    {
        await _mutex.WaitAsync(ct).ConfigureAwait(false);
        try
        {
            await ResetBookkeepingAsync(ct).ConfigureAwait(false);
            Store(connection);
            _credentials.CursorJson = null;
        }
        finally
        {
            _mutex.Release();
        }
    }

    /// <summary>
    /// Pairs with the hub described by <paramref name="link"/>. All its addresses are tried at once; the
    /// certificate must match the pinned fingerprint, so a stranger's server is refused.
    /// </summary>
    public async Task<PairResult> PairAsync(PairingLink link, string deviceName, string platform, CancellationToken ct = default)
    {
        await _mutex.WaitAsync(ct).ConfigureAwait(false);
        try
        {
            var address = await Selector(link.Fingerprint, null).SelectAsync(link.Addresses, link.HubId, ct: ct).ConfigureAwait(false);
            if (address == null)
                return new PairResult.Failure($"Couldn't reach \"{link.Name}\". Check that it is running and that this device is on the same network, or on Tailscale.");
            PairResponse response;
            try
            {
                using var api = _apiFactory(address.BaseUrl, link.Fingerprint, null);
                response = await api.PairAsync(link.Token, deviceName, platform, ct).ConfigureAwait(false);
            }
            catch (HubApiException e)
            {
                return new PairResult.Failure(e.Status switch
                {
                    401 => "That pairing code has already been used or has expired. Generate a new one on the host and try again.",
                    429 => "Too many failed attempts. Wait a few minutes and try again.",
                    _ => e.Message,
                });
            }
            catch (IOException) when (!ct.IsCancellationRequested)
            {
                return new PairResult.Failure($"Lost the connection to \"{link.Name}\" while pairing. Try again.");
            }
            if (response.HubId != link.HubId) return new PairResult.Failure("The hub's identity changed while pairing; nothing was saved.");

            var connection = new HubConnection(
                link.HubId, link.Kind, string.IsNullOrWhiteSpace(response.HubName) ? link.Name : response.HubName, link.Fingerprint,
                link.Addresses.Select(a => a.ToString()).ToList(), response.DeviceId, response.DeviceToken, address.ToString());
            await ResetBookkeepingAsync(ct).ConfigureAwait(false);
            Store(connection);
            _credentials.CursorJson = null;
            return new PairResult.Success(connection);
        }
        finally
        {
            _mutex.Release();
        }
    }

    /// <summary>Forgets the hub; the library stays as it is. With <paramref name="tellHub"/> the hub is asked to remove this device (best effort).</summary>
    public async Task DisconnectAsync(bool tellHub = true, CancellationToken ct = default)
    {
        await _mutex.WaitAsync(ct).ConfigureAwait(false);
        try
        {
            var connection = Connection;
            if (connection != null && tellHub)
            {
                try
                {
                    var addresses = connection.Addresses.Select(HubAddress.TryParse).OfType<HubAddress>().ToList();
                    var lastGood = connection.LastGoodAddress is { } g ? HubAddress.TryParse(g) : null;
                    if (await Selector(connection.Fingerprint, null).SelectAsync(addresses, connection.HubId, lastGood, ct).ConfigureAwait(false) is { } address)
                    {
                        using var api = _apiFactory(address.BaseUrl, connection.Fingerprint, connection.DeviceToken);
                        await api.RemoveThisDeviceAsync(ct).ConfigureAwait(false);
                    }
                }
                catch (IOException)
                {
                    // Unreachable: it is forgotten here all the same.
                }
            }
            Store(null);
            _credentials.CursorJson = null;
            await ResetBookkeepingAsync(ct).ConfigureAwait(false);
            SetState(_ => new SyncState());
        }
        finally
        {
            _mutex.Release();
        }
    }

    private void Store(HubConnection? connection)
    {
        _credentials.ConnectionJson = connection?.ToJson();
        ConnectionChanged?.Invoke(this, connection);
    }

    private ConnectionSelector Selector(string fingerprint, Action<long, long>? onInfo) => new(async (address, ct) =>
    {
        var sent = _now();
        using var api = _apiFactory(address.BaseUrl, fingerprint, null);
        var info = await api.InfoAsync(ct).ConfigureAwait(false);
        onInfo?.Invoke(sent, info.ServerTime);
        return info;
    }, _probeTimeout);

    // ---- a pass ---------------------------------------------------------------------------------------------

    public async Task<SyncOutcome> RunOnceAsync(CancellationToken ct = default)
    {
        await _mutex.WaitAsync(ct).ConfigureAwait(false);
        try
        {
            if (Volatile.Read(ref _disposed) == 1 || Connection is not { } connection) return new SyncOutcome.NotConnected();
            SetState(s => s with { Running = true, Phase = "Connecting" });
            SyncOutcome outcome;
            try
            {
                outcome = await PassAsync(connection, ct).ConfigureAwait(false);
            }
            catch (OperationCanceledException) when (ct.IsCancellationRequested)
            {
                SetState(s => s with { Running = false, Phase = null });
                throw;
            }
            catch (HubApiException e)
            {
                outcome = e.IsUnauthorized ? new SyncOutcome.Revoked() : new SyncOutcome.Failed(e.Message);
            }
            catch (IOException e)
            {
                outcome = new SyncOutcome.Offline(e.Message);
            }
            catch (Exception e) when (e is not OutOfMemoryException)
            {
                outcome = new SyncOutcome.Failed(e.Message);
            }
            finally
            {
                if (_applier.Wrote)
                {
                    _applier.Wrote = false;
                    _library.SyncRaiseChanged();
                }
                if (_applier.WroteChats)
                {
                    _applier.WroteChats = false;
                    ChatsArrived?.Invoke(this, EventArgs.Empty);
                }
            }
            SetState(s => s with
            {
                Running = false, Phase = null, LastOutcome = outcome,
                LastSuccessAt = outcome is SyncOutcome.Success ? _now() : s.LastSuccessAt,
            });
            return outcome;
        }
        finally
        {
            _mutex.Release();
        }
    }

    private sealed class Counters
    {
        public int Pulled, Pushed, AudioDownloaded, AudioUploaded, ConflictsLost;
    }

    private async Task<SyncOutcome> PassAsync(HubConnection connection, CancellationToken ct)
    {
        var epoch = await EnsureEpochAsync(ct).ConfigureAwait(false);
        var cursor = SyncCursor.FromJson(_credentials.CursorJson) is { } c && c.Epoch == epoch && c.HubId == connection.HubId ? c : null;
        if (cursor == null)
        {
            // First pass with this hub, or the database was restored or wiped while the cursor survived: start from the beginning.
            await WriteAsync(db => { db.ClearStates(); db.MarkAllBlobsNotOnHub(); }, ct).ConfigureAwait(false);
            cursor = new SyncCursor(epoch, connection.HubId, 0);
        }

        SetState(s => s with { Phase = $"Looking for {connection.Name}" });
        var addresses = connection.Addresses.Select(HubAddress.TryParse).OfType<HubAddress>().ToList();
        long? skew = null;
        var selector = Selector(connection.Fingerprint, (sent, serverTime) => skew = (sent + _now()) / 2 - serverTime);
        var lastGood = connection.LastGoodAddress is { } g ? HubAddress.TryParse(g) : null;
        var address = await selector.SelectAsync(addresses, connection.HubId, lastGood, ct).ConfigureAwait(false);
        if (address == null) return new SyncOutcome.Offline($"Can't reach {connection.Name} right now");
        if (address.ToString() != connection.LastGoodAddress) Store(connection with { LastGoodAddress = address.ToString() });

        using var api = _apiFactory(address.BaseUrl, connection.Fingerprint, connection.DeviceToken);
        var floor = await _library.SyncReadAsync(a => long.TryParse(a.Db.Meta(MetaClockFloor), NumberStyles.AllowLeadingSign, CultureInfo.InvariantCulture, out var f) ? f : 0L, ct).ConfigureAwait(false);
        var clock = new RecordClock(_now, floor);
        var counters = new Counters();
        try
        {
            SetState(s => s with { Phase = "Checking this device for changes" });
            await WriteAsync(db => db.BackfillSyncIds(), ct).ConfigureAwait(false);
            await DetectLocalChangesAsync(connection.DeviceId, clock, ct).ConfigureAwait(false);

            SetState(s => s with { Phase = "Receiving changes" });
            await PullAsync(api, cursor, clock, counters, ct).ConfigureAwait(false);
            await RetryUnappliedAsync(api, counters, ct).ConfigureAwait(false);
            // Applying can change identities (an adopted playlist is re-keyed); pick up the residue.
            await DetectLocalChangesAsync(connection.DeviceId, clock, ct).ConfigureAwait(false);

            if (BeforePush is { } hook) await hook().ConfigureAwait(false);
            SetState(s => s with { Phase = "Sending changes" });
            await PushAsync(api, connection.DeviceId, clock, counters, ct).ConfigureAwait(false);
        }
        finally
        {
            // Even a failed pass may have advanced the clock; never let a later pass stamp below it.
            var final = clock.Floor;
            await WriteAsync(db => db.PutMeta(MetaClockFloor, SyncDao.Invariant(final)), CancellationToken.None).ConfigureAwait(false);
        }

        var waiting = await _library.SyncReadAsync(a => a.Db.UnappliedStates().Count(s => s.RecordType == RecordTypes.Song && !s.Deleted), ct).ConfigureAwait(false);
        return new SyncOutcome.Success(new SyncSummary(counters.Pulled, counters.Pushed, counters.AudioDownloaded, counters.AudioUploaded, waiting, counters.ConflictsLost, skew));
    }

    // ---- 1. local changes --------------------------------------------------------------------------------------

    private Task DetectLocalChangesAsync(string deviceId, RecordClock clock, CancellationToken ct) =>
        _library.SyncWriteAsync(a =>
        {
            var snapshot = _mapper.Snapshot(a);
            var states = a.Db.AllStates().ToDictionary(s => s.Id);
            var changed = new List<SyncStateRow>();
            foreach (var (id, row) in snapshot.Rows)
            {
                if (!states.TryGetValue(id, out var state))
                {
                    // Never synced: stamped with its own creation time. The clock learns it (bounded), so later edits stamp above.
                    clock.Observe(Math.Min(row.NaturalTs, _now() + SyncProtocol.MaxFutureSkewMs));
                    changed.Add(NewState(id, row.NaturalTs, deviceId, row.Fingerprint));
                }
                else if (state.Deleted || state.Fingerprint != row.Fingerprint)
                {
                    // Back after a delete (a fresh decision), or edited here.
                    changed.Add(NewState(id, clock.Next(), deviceId, row.Fingerprint));
                }
            }
            foreach (var (id, state) in states)
            {
                // Gone locally: a delete, unless never applied here, deliberately ignored, or only undescribable right now.
                if (!state.Deleted && state.Applied && state.Fingerprint != Ignored && !snapshot.Rows.ContainsKey(id) && !snapshot.Skipped.Contains(id))
                    changed.Add(new SyncStateRow(id.Type, id.Key, clock.Next(), deviceId, Deleted: true, Dirty: true, Applied: true, Fingerprint: ""));
            }
            if (changed.Count > 0) a.Db.UpsertStates(changed);
            return true;
        }, raiseChanged: false, ct);

    private static SyncStateRow NewState(RecordId id, long modifiedAt, string deviceId, string fingerprint) =>
        new(id.Type, id.Key, Math.Max(modifiedAt, 0), deviceId, Deleted: false, Dirty: true, Applied: true, Fingerprint: fingerprint);

    // ---- 2. pull --------------------------------------------------------------------------------------------------

    private async Task PullAsync(HubApi api, SyncCursor start, RecordClock clock, Counters counters, CancellationToken ct)
    {
        var cursor = start;
        while (true)
        {
            var page = await api.ChangesAsync(cursor.Seq, PageSize, ct).ConfigureAwait(false);
            if (page.ResetRequired && cursor.Seq > 0)
            {
                cursor = cursor with { Seq = 0 };
                continue;
            }
            // Dependencies first within a page; the hub's order is kept within a kind (OrderBy is stable).
            foreach (var record in page.Records.OrderBy(r => RecordMapper.DependencyRank(r.Type)))
            {
                clock.Observe(record.ModifiedAt);
                counters.Pulled++;
                var local = await _library.SyncReadAsync(a => a.Db.State(record.Type, record.Key), ct).ConfigureAwait(false);
                // Equal or older than what we already have (our own pushes coming back included): nothing to do.
                if (local != null && !record.Version.IsNewerThan(new RecordVersion(local.ModifiedAt, local.DeviceId))) continue;
                var state = await ApplyRemoteAsync(record, api, counters, ct).ConfigureAwait(false);
                await WriteAsync(db => db.UpsertStates([state]), ct).ConfigureAwait(false);
            }
            var advanced = page.NextSeq > cursor.Seq;
            cursor = cursor with { Seq = Math.Max(cursor.Seq, page.NextSeq) };
            _credentials.CursorJson = cursor.ToJson();
            if (!page.HasMore || !advanced) break;
        }
    }

    /// <summary>Applies one remote record (it already won) and returns the state to remember for it.</summary>
    private async Task<SyncStateRow> ApplyRemoteAsync(SyncRecord record, HubApi api, Counters counters, CancellationToken ct)
    {
        if (record.Deleted)
        {
            await _applier.ApplyDeleteAsync(record.Type, record.Key, ct).ConfigureAwait(false);
            return new SyncStateRow(record.Type, record.Key, record.ModifiedAt, record.DeviceId, Deleted: true, Dirty: false, Applied: true, Fingerprint: "");
        }
        var result = await _applier.ApplyAsync(record.Type, record.Key, record.Fields, (videoId, audio) => FetchAudioAsync(api, videoId, audio, counters, ct), ct).ConfigureAwait(false);
        return result switch
        {
            ApplyResult.Applied applied => new SyncStateRow(record.Type, record.Key, record.ModifiedAt, record.DeviceId, false, false, true, applied.Fingerprint),
            // Remember the data so it can be retried without asking the hub again.
            ApplyResult.Pending => new SyncStateRow(record.Type, record.Key, record.ModifiedAt, record.DeviceId, false, false, false, "", SyncJson.Print(record.Fields)),
            _ => new SyncStateRow(record.Type, record.Key, record.ModifiedAt, record.DeviceId, false, false, true, Ignored),
        };
    }

    private async Task<FileInfo?> FetchAudioAsync(HubApi api, string videoId, SongAudio audio, Counters counters, CancellationToken ct)
    {
        // A computer on mains power and a home network: nothing to hold back (no Wi-Fi-only setting on the PC).
        SetState(s => s with { Phase = "Downloading songs" });
        try
        {
            var file = await _blobs.FetchAsync(api, videoId, audio, ct).ConfigureAwait(false);
            counters.AudioDownloaded++;
            return file;
        }
        catch (HubApiException e) when (!e.IsUnauthorized)
        {
            return null; // missing on the hub or refused: stays pending, retried next pass
        }
        catch (IOException e) when (e is not HubApiException && !ct.IsCancellationRequested)
        {
            return null; // offline or corrupt: stays pending (a corrupt partial file was already removed)
        }
    }

    // ---- 3. retry ---------------------------------------------------------------------------------------------------

    private async Task RetryUnappliedAsync(HubApi api, Counters counters, CancellationToken ct)
    {
        var pending = (await _library.SyncReadAsync(a => a.Db.UnappliedStates(), ct).ConfigureAwait(false))
            .Where(s => !s.Deleted && s.PendingPayload != null)
            .OrderBy(s => RecordMapper.DependencyRank(s.RecordType))
            .ToList();
        foreach (var state in pending)
        {
            JsonObject? fields;
            try { fields = SyncJson.ParseObject(state.PendingPayload!); }
            catch (FormatException) { fields = null; }
            if (fields == null)
            {
                await WriteAsync(db => db.UpsertStates([state with { Applied = true, Fingerprint = Ignored, PendingPayload = null }]), ct).ConfigureAwait(false);
                continue;
            }
            var result = await _applier.ApplyAsync(state.RecordType, state.RecordKey, fields, (videoId, audio) => FetchAudioAsync(api, videoId, audio, counters, ct), ct).ConfigureAwait(false);
            SyncStateRow? update = result switch
            {
                ApplyResult.Applied applied => state with { Applied = true, Fingerprint = applied.Fingerprint, PendingPayload = null },
                ApplyResult.Ignored => state with { Applied = true, Fingerprint = Ignored, PendingPayload = null },
                _ => null,
            };
            if (update != null) await WriteAsync(db => db.UpsertStates([update]), ct).ConfigureAwait(false);
        }
    }

    // ---- 4. push ------------------------------------------------------------------------------------------------------

    private async Task PushAsync(HubApi api, string deviceId, RecordClock clock, Counters counters, CancellationToken ct)
    {
        var attempted = new HashSet<RecordId>();
        while (true)
        {
            var dirty = (await _library.SyncReadAsync(a => a.Db.DirtyStates(PushBatch), ct).ConfigureAwait(false)).Where(s => !attempted.Contains(s.Id)).ToList();
            if (dirty.Count == 0) break;
            foreach (var s in dirty) attempted.Add(s.Id);
            var snapshot = await _library.SyncReadAsync(_mapper.Snapshot, ct).ConfigureAwait(false);

            var outgoing = new List<(SyncStateRow State, SyncRecord Record, string Fingerprint)>();
            foreach (var state in dirty)
            {
                if (state.Deleted)
                {
                    outgoing.Add((state, new SyncRecord(state.RecordType, state.RecordKey, state.ModifiedAt, deviceId, Deleted: true), ""));
                    continue;
                }
                // Changed or removed since detection: the next pass sorts it out.
                if (!snapshot.Rows.TryGetValue(state.Id, out var row)) continue;
                var fields = row.Fields;
                if (state.RecordType == RecordTypes.Song)
                {
                    if (await SongFieldsWithAudioAsync(api, state.RecordKey, row, counters, ct).ConfigureAwait(false) is not { } withAudio) continue;
                    fields = withAudio;
                }
                outgoing.Add((state, new SyncRecord(state.RecordType, state.RecordKey, state.ModifiedAt, deviceId, false, SyncJson.Clone(fields)), row.Fingerprint));
            }
            if (outgoing.Count == 0) continue;

            var response = await api.PushAsync(outgoing.Select(o => o.Record).ToList(), ct).ConfigureAwait(false);
            var updates = new List<SyncStateRow>();
            for (var i = 0; i < response.Results.Count && i < outgoing.Count; i++)
            {
                var (state, _, fingerprint) = outgoing[i];
                var result = response.Results[i];
                if (result.Status == PushStatus.Accepted)
                {
                    counters.Pushed++;
                    updates.Add(state with { Dirty = false, Fingerprint = state.Deleted ? "" : fingerprint });
                }
                else if (result.Status == PushStatus.Superseded)
                {
                    counters.ConflictsLost++;
                    if (result.Winner is { } winner)
                    {
                        clock.Observe(winner.ModifiedAt);
                        updates.Add(await ApplyRemoteAsync(winner, api, counters, ct).ConfigureAwait(false));
                    }
                    else
                    {
                        updates.Add(state with { Dirty = false });
                    }
                }
            }
            await WriteAsync(db => db.UpsertStates(updates), ct).ConfigureAwait(false);

            // The hub knows these songs but lost their audio: send it again.
            foreach (var name in response.NeedBlobs) await UploadNeededBlobAsync(api, name, counters, ct).ConfigureAwait(false);
        }
    }

    /// <summary>
    /// A song's fields with its audio described, after making sure the hub has the audio; null when it
    /// cannot be uploaded now (the record stays dirty, so no device sees a song it cannot download).
    /// </summary>
    private async Task<JsonObject?> SongFieldsWithAudioAsync(HubApi api, string videoId, LocalRow row, Counters counters, CancellationToken ct)
    {
        var song = await _library.SyncReadAsync(a => a.Db.SongByVideoId(videoId), ct).ConfigureAwait(false);
        if (song == null || RecordMapper.SongFile(song) is not { } file) return null;
        var ext = song.SourceFormat;
        var sha = await _index.Sha256Async(videoId, ext, file, ct).ConfigureAwait(false);
        SetState(s => s with { Phase = $"Uploading {song.Title}" });
        try
        {
            if (await _blobs.EnsureOnHubAsync(api, videoId, ext, file, force: false, ct).ConfigureAwait(false)) counters.AudioUploaded++;
        }
        catch (HubApiException e) when (!e.IsUnauthorized)
        {
            return null;
        }
        catch (IOException e) when (e is not HubApiException && !ct.IsCancellationRequested)
        {
            return null;
        }
        var fields = new JsonObject();
        foreach (var (name, value) in row.Fields)
            fields[name] = name == "audio" ? new JsonObject { ["ext"] = ext, ["bytes"] = file.Length, ["sha256"] = sha } : value?.DeepClone();
        return fields;
    }

    private async Task UploadNeededBlobAsync(HubApi api, string name, Counters counters, CancellationToken ct)
    {
        if (BlobNames.Parse(name) is not var (videoId, ext)) return;
        var song = await _library.SyncReadAsync(a => a.Db.SongByVideoId(videoId), ct).ConfigureAwait(false);
        if (song == null || song.SourceFormat != ext || RecordMapper.SongFile(song) is not { } file) return;
        try
        {
            if (await _blobs.EnsureOnHubAsync(api, videoId, ext, file, force: true, ct).ConfigureAwait(false)) counters.AudioUploaded++;
        }
        catch (HubApiException e) when (!e.IsUnauthorized)
        {
        }
        catch (IOException e) when (e is not HubApiException && !ct.IsCancellationRequested)
        {
            // Offline mid-way; the hub reports it as needed again next time.
        }
    }

    // ---- helpers ------------------------------------------------------------------------------------------------------

    private Task<string> EnsureEpochAsync(CancellationToken ct) =>
        _library.SyncWriteAsync(a =>
        {
            if (a.Db.Meta(MetaDbEpoch) is { } epoch) return epoch;
            var created = Guid.NewGuid().ToString();
            a.Db.PutMeta(MetaDbEpoch, created);
            return created;
        }, raiseChanged: false, ct);

    /// <summary>Forgets what was synced (switching hubs). The library itself is untouched.</summary>
    private Task ResetBookkeepingAsync(CancellationToken ct) =>
        WriteAsync(db => { db.ClearStates(); db.MarkAllBlobsNotOnHub(); db.DeleteMeta(MetaClockFloor); }, ct);

    private Task WriteAsync(Action<Microsoft.Data.Sqlite.SqliteConnection> work, CancellationToken ct) =>
        _library.SyncWriteAsync(a => { work(a.Db); return true; }, raiseChanged: false, ct);

    private void SetState(Func<SyncState, SyncState> change)
    {
        SyncState now;
        lock (_stateLock)
        {
            _state = change(_state);
            now = _state;
        }
        StateChanged?.Invoke(this, now);
    }

    /// <summary>
    /// The hub (in this process) replaces a file in the music folder with another device's upload. If the
    /// song's synced state described the old file, it now describes the new one: the change came from the
    /// hub, and the record that goes with the file arrives with the next pull.
    /// </summary>
    public Task<Hub.PutResult> CommitHubFileAsync(string name, Func<Hub.PutResult> commit, CancellationToken ct = default) =>
        _library.SyncWriteAsync(a =>
        {
            if (BlobNames.Parse(name) is not var (videoId, ext)) return commit();
            var id = new RecordId(RecordTypes.Song, videoId);
            var song = a.Db.SongByVideoId(videoId);
            var before = song != null && song.SourceFormat == ext ? _mapper.ReadOne(a, id) : null;
            var state = before != null ? a.Db.State(id.Type, id.Key) : null;
            var result = commit();
            if (result == Hub.PutResult.Stored && before != null && state != null && state.Fingerprint == before.Fingerprint
                && _mapper.ReadOne(a, id) is { } after && after.Fingerprint != state.Fingerprint)
                a.Db.UpsertStates([state with { Fingerprint = after.Fingerprint }]);
            return result;
        }, raiseChanged: false, ct);

    /// <summary>Completes once no pass, pairing or disconnect is running (shutdown waits for this before closing the library).</summary>
    public async Task WhenIdleAsync()
    {
        await _mutex.WaitAsync().ConfigureAwait(false);
        _mutex.Release();
    }

    /// <summary>Later calls report <see cref="SyncOutcome.NotConnected"/>; nothing is left open (the semaphore owns no handle).</summary>
    public void Dispose() => Interlocked.Exchange(ref _disposed, 1);
}
