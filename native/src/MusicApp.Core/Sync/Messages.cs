using System.Text.Json.Nodes;

namespace MusicApp.Core.Sync;

/// <summary>
/// One synced thing (a song, playlist, entry, preference...): an opaque last-writer-wins entry keyed by
/// (<see cref="Type"/>, <see cref="Key"/>). A deleted record is a tombstone with empty
/// <see cref="Fields"/>. <see cref="Seq"/> is assigned by the hub; clients send 0.
/// </summary>
public sealed record SyncRecord(string Type, string Key, long ModifiedAt, string DeviceId, bool Deleted = false, JsonObject? FieldsOrNull = null, long Seq = 0)
{
    /// <summary>The record's data; empty for a tombstone. (Computed, so <c>with { FieldsOrNull = ... }</c> stays consistent.)</summary>
    public JsonObject Fields => FieldsOrNull ?? [];

    public RecordVersion Version => new(ModifiedAt, DeviceId);

    public JsonObject ToJson() => new()
    {
        ["type"] = Type,
        ["key"] = Key,
        ["modifiedAt"] = ModifiedAt,
        ["deviceId"] = DeviceId,
        ["deleted"] = Deleted,
        ["fields"] = SyncJson.Clone(Fields),
        ["seq"] = Seq,
    };

    public static SyncRecord FromJson(JsonObject o) => new(
        SyncJson.RequireString(o, "type"),
        SyncJson.RequireString(o, "key"),
        SyncJson.RequireLong(o, "modifiedAt"),
        SyncJson.RequireString(o, "deviceId"),
        SyncJson.OptionalBool(o, "deleted", false),
        SyncJson.OptionalObject(o, "fields") is { } f ? SyncJson.Clone(f) : null,
        SyncJson.OptionalLong(o, "seq") ?? 0);

    public static SyncRecord Parse(string json) => FromJson(SyncJson.ParseObject(json));

    /// <summary>A copy with other fields (records are immutable, but <see cref="JsonObject"/> is not).</summary>
    public SyncRecord WithFields(JsonObject fields) => this with { FieldsOrNull = fields };
}

/// <summary>What <c>GET /v1/info</c> says; needs no credentials so a client can probe an address.</summary>
public sealed record HubInfo(string HubId, string Kind, string Name, int Protocol, long ServerTime)
{
    public JsonObject ToJson() => new() { ["hubId"] = HubId, ["kind"] = Kind, ["name"] = Name, ["protocol"] = Protocol, ["serverTime"] = ServerTime };

    public static HubInfo Parse(string json)
    {
        var o = SyncJson.ParseObject(json);
        return new(SyncJson.RequireString(o, "hubId"), SyncJson.RequireString(o, "kind"), SyncJson.RequireString(o, "name"),
            checked((int)SyncJson.RequireLong(o, "protocol")), SyncJson.RequireLong(o, "serverTime"));
    }
}

public sealed record PairRequest(string Token, string DeviceName, string Platform)
{
    public JsonObject ToJson() => new() { ["token"] = Token, ["deviceName"] = DeviceName, ["platform"] = Platform };

    public static PairRequest Parse(string json)
    {
        var o = SyncJson.ParseObject(json);
        return new(SyncJson.RequireString(o, "token"), SyncJson.RequireString(o, "deviceName"), SyncJson.RequireString(o, "platform"));
    }

    public override string ToString() => $"PairRequest(token=<redacted>, deviceName={DeviceName}, platform={Platform})";
}

public sealed record PairResponse(string DeviceId, string DeviceToken, string HubId, string HubName)
{
    public JsonObject ToJson() => new() { ["deviceId"] = DeviceId, ["deviceToken"] = DeviceToken, ["hubId"] = HubId, ["hubName"] = HubName };

    public static PairResponse Parse(string json)
    {
        var o = SyncJson.ParseObject(json);
        return new(SyncJson.RequireString(o, "deviceId"), SyncJson.RequireString(o, "deviceToken"), SyncJson.RequireString(o, "hubId"), SyncJson.RequireString(o, "hubName"));
    }

    public override string ToString() => $"PairResponse(deviceId={DeviceId}, deviceToken=<redacted>, hubId={HubId}, hubName={HubName})";
}

/// <summary>A page of the hub's change log. <see cref="ResetRequired"/> is reserved: the client must then pull from 0.</summary>
public sealed record ChangesResponse(IReadOnlyList<SyncRecord> Records, long NextSeq, bool HasMore, bool ResetRequired = false)
{
    public JsonObject ToJson() => new()
    {
        ["records"] = new JsonArray(Records.Select(r => (JsonNode)r.ToJson()).ToArray()),
        ["nextSeq"] = NextSeq,
        ["hasMore"] = HasMore,
        ["resetRequired"] = ResetRequired,
    };

    public static ChangesResponse Parse(string json)
    {
        var o = SyncJson.ParseObject(json);
        return new(RecordsOf(SyncJson.RequireArray(o, "records")), SyncJson.RequireLong(o, "nextSeq"),
            o["hasMore"] is null ? throw new FormatException("Field 'hasMore' is missing") : SyncJson.OptionalBool(o, "hasMore", false),
            SyncJson.OptionalBool(o, "resetRequired", false));
    }

    internal static List<SyncRecord> RecordsOf(JsonArray array) =>
        array.Select(n => n as JsonObject ?? throw new FormatException("A record must be an object")).Select(SyncRecord.FromJson).ToList();
}

public sealed record PushRequest(IReadOnlyList<SyncRecord> Records)
{
    public JsonObject ToJson() => new() { ["records"] = new JsonArray(Records.Select(r => (JsonNode)r.ToJson()).ToArray()) };

    public static PushRequest Parse(string json) => new(ChangesResponse.RecordsOf(SyncJson.RequireArray(SyncJson.ParseObject(json), "records")));
}

public sealed record PushResult(string Type, string Key, string Status, SyncRecord? Winner = null)
{
    public JsonObject ToJson()
    {
        var o = new JsonObject { ["type"] = Type, ["key"] = Key, ["status"] = Status };
        if (Winner != null) o["winner"] = Winner.ToJson(); // explicitNulls = false: a null winner is left out
        return o;
    }

    public static PushResult FromJson(JsonObject o) => new(
        SyncJson.RequireString(o, "type"), SyncJson.RequireString(o, "key"), SyncJson.RequireString(o, "status"),
        SyncJson.OptionalObject(o, "winner") is { } w ? SyncRecord.FromJson(w) : null);
}

/// <summary><see cref="NeedBlobs"/>: blob names the hub knows from song records but does not have yet.</summary>
public sealed record PushResponse(IReadOnlyList<PushResult> Results, IReadOnlyList<string> NeedBlobs)
{
    public PushResponse(IReadOnlyList<PushResult> results) : this(results, []) { }

    public JsonObject ToJson() => new()
    {
        ["results"] = new JsonArray(Results.Select(r => (JsonNode)r.ToJson()).ToArray()),
        ["needBlobs"] = new JsonArray(NeedBlobs.Select(n => (JsonNode)JsonValue.Create(n)).ToArray()),
    };

    public static PushResponse Parse(string json)
    {
        var o = SyncJson.ParseObject(json);
        var results = SyncJson.RequireArray(o, "results").Select(n => PushResult.FromJson(n as JsonObject ?? throw new FormatException("A result must be an object"))).ToList();
        var need = SyncJson.OptionalArray(o, "needBlobs")?.Select(n => n is JsonValue v && v.TryGetValue<string>(out var s) ? s : throw new FormatException("A blob name must be a string")).ToList() ?? [];
        return new(results, need);
    }
}

public sealed record ApiError(string Error, string Message)
{
    public JsonObject ToJson() => new() { ["error"] = Error, ["message"] = Message };

    public static ApiError Parse(string json)
    {
        var o = SyncJson.ParseObject(json);
        return new(SyncJson.RequireString(o, "error"), SyncJson.RequireString(o, "message"));
    }
}

/// <summary>The <c>audio</c> field of a song record: the file that goes with it.</summary>
public sealed record SongAudio(string Ext, long Bytes, string Sha256)
{
    public JsonObject ToJson() => new() { ["ext"] = Ext, ["bytes"] = Bytes, ["sha256"] = Sha256 };

    public static SongAudio FromJson(JsonObject o) => new(SyncJson.RequireString(o, "ext"), SyncJson.RequireLong(o, "bytes"), SyncJson.RequireString(o, "sha256"));

    public static SongAudio Parse(string json) => FromJson(SyncJson.ParseObject(json));

    /// <summary>The audio of a song record's fields, or null when it is missing or malformed.</summary>
    public static SongAudio? Of(JsonObject fields)
    {
        if (fields["audio"] is not JsonObject a) return null;
        try { return FromJson(a); } catch (FormatException) { return null; }
    }
}
