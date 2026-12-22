using System.Text.Json;
using System.Text.Json.Nodes;

namespace MusicApp.Core.Sync.Engine;

/// <summary>
/// The hub this device is paired with, including its credentials (HubConnection in SyncModels.kt).
/// Stored as the same JSON the Kotlin app stored; <see cref="ToString"/> never prints the token.
/// </summary>
public sealed record HubConnection(
    string HubId,
    string Kind,
    string Name,
    string Fingerprint,
    IReadOnlyList<string> Addresses,
    string DeviceId,
    string DeviceToken,
    string? LastGoodAddress = null,
    bool IsLocalHost = false)
{
    public override string ToString() => $"HubConnection(hubId={HubId}, kind={Kind}, name={Name}, deviceId={DeviceId}, deviceToken=<redacted>)";

    public string ToJson()
    {
        var o = new JsonObject
        {
            ["hubId"] = HubId, ["kind"] = Kind, ["name"] = Name, ["fingerprint"] = Fingerprint,
            ["addresses"] = new JsonArray(Addresses.Select(a => (JsonNode)JsonValue.Create(a)!).ToArray()),
            ["deviceId"] = DeviceId, ["deviceToken"] = DeviceToken,
        };
        if (LastGoodAddress != null) o["lastGoodAddress"] = LastGoodAddress;
        o["isLocalHost"] = IsLocalHost;
        return SyncJson.Print(o);
    }

    public static HubConnection? FromJson(string? json)
    {
        if (json == null) return null;
        try
        {
            var o = SyncJson.ParseObject(json);
            return new HubConnection(
                SyncJson.RequireString(o, "hubId"), SyncJson.RequireString(o, "kind"), SyncJson.RequireString(o, "name"),
                SyncJson.RequireString(o, "fingerprint"),
                SyncJson.RequireArray(o, "addresses").Select(a => a?.GetValue<string>() ?? throw new FormatException("address")).ToList(),
                SyncJson.RequireString(o, "deviceId"), SyncJson.RequireString(o, "deviceToken"),
                SyncJson.OptionalString(o, "lastGoodAddress"),
                SyncJson.OptionalBool(o, "isLocalHost", false));
        }
        catch (Exception e) when (e is FormatException or JsonException or InvalidOperationException or KeyNotFoundException)
        {
            return null;
        }
    }
}

/// <summary>
/// How far this device has read the hub's change log, tagged with the database (<see cref="Epoch"/>)
/// and hub it was made for: a restored database or a different hub must not reuse it.
/// </summary>
public sealed record SyncCursor(string Epoch, string HubId, long Seq)
{
    public string ToJson() => SyncJson.Print(new JsonObject { ["epoch"] = Epoch, ["hubId"] = HubId, ["seq"] = Seq });

    public static SyncCursor? FromJson(string? json)
    {
        if (json == null) return null;
        try
        {
            var o = SyncJson.ParseObject(json);
            return new SyncCursor(SyncJson.RequireString(o, "epoch"), SyncJson.RequireString(o, "hubId"), SyncJson.RequireLong(o, "seq"));
        }
        catch (Exception e) when (e is FormatException or JsonException or InvalidOperationException or KeyNotFoundException)
        {
            return null;
        }
    }
}

/// <summary>Where the connection and cursor are kept (the secret store in the app, memory in tests).</summary>
public interface ISyncCredentialStore
{
    string? ConnectionJson { get; set; }
    string? CursorJson { get; set; }
}

public sealed class InMemorySyncCredentialStore : ISyncCredentialStore
{
    public string? ConnectionJson { get; set; }
    public string? CursorJson { get; set; }
}

/// <summary>What a sync pass accomplished, for the UI.</summary>
/// <param name="WaitingForAudio">Songs known from other devices whose audio has not arrived yet.</param>
/// <param name="ConflictsLost">Local edits that lost to a newer edit from another device.</param>
/// <param name="ClockSkewMs">How far this device's clock is ahead of the hub's (negative: behind), or null.</param>
public sealed record SyncSummary(
    int RecordsPulled = 0, int RecordsPushed = 0, int AudioDownloaded = 0, int AudioUploaded = 0,
    int WaitingForAudio = 0, int ConflictsLost = 0, long? ClockSkewMs = null);

/// <summary>How a pass ended.</summary>
public abstract record SyncOutcome
{
    private SyncOutcome() { }

    public sealed record Success(SyncSummary Summary) : SyncOutcome;

    public sealed record NotConnected : SyncOutcome;

    /// <summary>The hub could not be reached on any address; normal when away from home.</summary>
    public sealed record Offline(string Message) : SyncOutcome;

    /// <summary>The hub no longer recognises this device.</summary>
    public sealed record Revoked : SyncOutcome;

    public sealed record Failed(string Message) : SyncOutcome;
}

public abstract record PairResult
{
    private PairResult() { }

    public sealed record Success(HubConnection Connection) : PairResult;

    /// <summary><see cref="Message"/> is written for the user.</summary>
    public sealed record Failure(string Message) : PairResult;
}

/// <summary>What the sync screen shows about the engine.</summary>
public sealed record SyncState(bool Running = false, string? Phase = null, SyncOutcome? LastOutcome = null, long? LastSuccessAt = null);
