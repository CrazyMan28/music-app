using MusicApp.Core.Sync.Engine;

namespace MusicApp.Core.Tests.Sync.Engine;

/// <summary>The stored connection and cursor read and write exactly what the Kotlin app stored.</summary>
public sealed class SyncModelTests
{
    // HubConnection(...).toJson() from the Kotlin app (encodeDefaults, explicitNulls = false).
    private const string KotlinConnection =
        """{"hubId":"h-1","kind":"pc","name":"Desk","fingerprint":"fp","addresses":["192.168.1.2:8443","desk.tail.ts.net:8443"],"deviceId":"d-1","deviceToken":"tok","lastGoodAddress":"192.168.1.2:8443","isLocalHost":false}""";

    [Fact]
    public void A_connection_round_trips_in_the_kotlin_format_and_never_prints_its_token()
    {
        var c = HubConnection.FromJson(KotlinConnection)!;
        Assert.Equal(("h-1", "pc", "Desk", "fp", "d-1", "tok", "192.168.1.2:8443", false), (c.HubId, c.Kind, c.Name, c.Fingerprint, c.DeviceId, c.DeviceToken, c.LastGoodAddress, c.IsLocalHost));
        Assert.Equal(["192.168.1.2:8443", "desk.tail.ts.net:8443"], c.Addresses);
        Assert.Equal(KotlinConnection, c.ToJson());
        Assert.DoesNotContain("tok", c.ToString(), StringComparison.Ordinal);

        var noLastGood = c with { LastGoodAddress = null, IsLocalHost = true };
        Assert.Equal(KotlinConnection.Replace("\"lastGoodAddress\":\"192.168.1.2:8443\",", "").Replace("false", "true"), noLastGood.ToJson());
    }

    [Fact]
    public void Older_or_damaged_connections_read_leniently_or_not_at_all()
    {
        // isLocalHost was added later; unknown keys are ignored.
        var old = HubConnection.FromJson("""{"hubId":"h","kind":"relay","name":"n","fingerprint":"f","addresses":[],"deviceId":"d","deviceToken":"t","future":1}""")!;
        Assert.False(old.IsLocalHost);
        Assert.Null(old.LastGoodAddress);
        Assert.Null(HubConnection.FromJson(null));
        Assert.Null(HubConnection.FromJson("{"));
        Assert.Null(HubConnection.FromJson("""{"hubId":"h"}"""));
    }

    [Fact]
    public void A_cursor_round_trips_in_the_kotlin_format()
    {
        const string json = """{"epoch":"e-1","hubId":"h-1","seq":42}""";
        var cursor = SyncCursor.FromJson(json)!;
        Assert.Equal(new SyncCursor("e-1", "h-1", 42), cursor);
        Assert.Equal(json, cursor.ToJson());
        Assert.Null(SyncCursor.FromJson("""{"epoch":"e"}"""));
    }
}
