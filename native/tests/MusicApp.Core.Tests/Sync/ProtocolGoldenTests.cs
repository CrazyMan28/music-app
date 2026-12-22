using System.Text.Json.Nodes;
using MusicApp.Core.Sync;

namespace MusicApp.Core.Tests.Sync;

/// <summary>The C# protocol must produce exactly what the Kotlin one (the phone) produces.</summary>
public sealed class ProtocolGoldenTests
{
    public static IEnumerable<object[]> Fingerprints() => Golden.Rows("fingerprints");
    public static IEnumerable<object[]> Links() => Golden.Rows("links");
    public static IEnumerable<object[]> ParseCases() => Golden.Rows("parse");
    public static IEnumerable<object[]> Addresses() => Golden.Rows("addresses");
    public static IEnumerable<object[]> Versions() => Golden.Rows("versions");
    public static IEnumerable<object[]> QrCodes() => Golden.Rows("qr");

    [Theory, MemberData(nameof(Fingerprints))]
    public void Fields_print_and_fingerprint_like_kotlinx(string row)
    {
        var c = JsonNode.Parse(row)!.AsObject();
        var fields = c["fields"]!.AsObject();

        Assert.Equal(c["toString"]!.GetValue<string>(), SyncJson.Print(fields));
        Assert.Equal(c["fingerprint"]!.GetValue<string>(), SyncJson.Fingerprint(fields));
    }

    [Fact]
    public void Fields_built_in_code_print_like_fields_parsed_from_the_wire()
    {
        var built = new JsonObject { ["title"] = "quote \" and backslash \\", ["artist"] = "A", ["durationMs"] = 123456L, ["addedAt"] = 1700000000000L };
        var golden = Golden.Array("fingerprints")[2]!["fingerprint"]!.GetValue<string>();

        Assert.Equal(golden, SyncJson.Fingerprint(built));
    }

    [Fact]
    public void Records_encode_byte_for_byte()
    {
        var records = Golden.Array("records").Select(n => n!.GetValue<string>()).ToList();
        foreach (var json in records)
        {
            var record = SyncRecord.Parse(json);
            Assert.Equal(json, SyncJson.Print(record.ToJson()));
        }
        var first = SyncRecord.Parse(records[0]);
        Assert.Equal("song", first.Type);
        Assert.Equal("dQw4w9WgXcQ", first.Key);
        Assert.Equal(1700000000123, first.ModifiedAt);
        Assert.False(first.Deleted);
        var second = SyncRecord.Parse(records[1]);
        Assert.True(second.Deleted);
        Assert.Equal(42, second.Seq);
        Assert.Equal(RecordKeys.Join("system:liked", "dQw4w9WgXcQ"), second.Key);
    }

    [Fact]
    public void Messages_encode_byte_for_byte()
    {
        var m = Golden.Object("messages");
        string G(string name) => m[name]!.GetValue<string>();

        Assert.Equal(G("hubInfo"), SyncJson.Print(new HubInfo("hub-1234-5678", HubKind.Pc, "My PC", SyncProtocol.Version, 1700000000000).ToJson()));
        Assert.Equal(G("pairRequest"), SyncJson.Print(new PairRequest("tok_abcdefghijklmnop", "Laptop", "linux").ToJson()));
        Assert.Equal(G("pairResponse"), SyncJson.Print(new PairResponse("dev-id", "dev-token", "hub-id", "Hub").ToJson()));
        Assert.Equal(G("apiError"), SyncJson.Print(new ApiError("invalid_code", "That pairing code is not valid.").ToJson()));
        Assert.Equal(G("songAudio"), SyncJson.Print(new SongAudio("webm", 99, string.Concat(Enumerable.Repeat("cd", 32))).ToJson()));

        foreach (var name in new[] { "changes", "push", "pushResponse", "pushResponseNoBlobs", "hubInfo", "pairRequest", "pairResponse", "apiError", "songAudio" })
        {
            var text = G(name);
            JsonObject reencoded = name switch
            {
                "changes" => ChangesResponse.Parse(text).ToJson(),
                "push" => PushRequest.Parse(text).ToJson(),
                "pushResponse" or "pushResponseNoBlobs" => PushResponse.Parse(text).ToJson(),
                "hubInfo" => HubInfo.Parse(text).ToJson(),
                "pairRequest" => PairRequest.Parse(text).ToJson(),
                "pairResponse" => PairResponse.Parse(text).ToJson(),
                "apiError" => ApiError.Parse(text).ToJson(),
                _ => SongAudio.Parse(text).ToJson(),
            };
            Assert.Equal(text, SyncJson.Print(reencoded));
        }
    }

    [Fact]
    public void Decoding_ignores_unknown_keys_and_fills_defaults_like_kotlinx()
    {
        var r = SyncRecord.Parse("""{"type":"pref","key":"accent","modifiedAt":3,"deviceId":"d","future":1}""");
        Assert.False(r.Deleted);
        Assert.Empty(r.Fields);
        Assert.Equal(0, r.Seq);
        var changes = ChangesResponse.Parse("""{"records":[],"nextSeq":0,"hasMore":false}""");
        Assert.False(changes.ResetRequired);
        Assert.Empty(PushResponse.Parse("""{"results":[]}""").NeedBlobs);
        Assert.Throws<FormatException>(() => SyncRecord.Parse("""{"type":"pref"}"""));
        Assert.Throws<FormatException>(() => SyncRecord.Parse("not json"));
    }

    [Theory, MemberData(nameof(Links))]
    public void Pairing_links_encode_byte_for_byte(string row)
    {
        var c = JsonNode.Parse(row)!.AsObject();
        var link = new PairingLink("hub-1234-5678", new string('A', 43), "tok_ABCDEFGHIJKLMNOP-_",
            [new HubAddress("192.168.1.10", 8443), new HubAddress("fd7a:115c::1", 8443), new HubAddress("laptop.tail1234.ts.net", 443)],
            c["name"]!.GetValue<string>(), HubKind.Pc);

        Assert.Equal(c["encoded"]!.GetValue<string>(), link.Encode());
    }

    [Theory, MemberData(nameof(ParseCases))]
    public void Pairing_links_parse_and_fail_with_the_same_words(string row)
    {
        var c = JsonNode.Parse(row)!.AsObject();
        var input = c["input"]!.GetValue<string>();
        if (c["ok"]!.GetValue<bool>())
        {
            var link = PairingLink.Parse(input);
            Assert.Equal(c["hubId"]!.GetValue<string>(), link.HubId);
            Assert.Equal(c["fingerprint"]!.GetValue<string>(), link.Fingerprint);
            Assert.Equal(c["token"]!.GetValue<string>(), link.Token);
            Assert.Equal(c["addresses"]!.AsArray().Select(a => a!.GetValue<string>()), link.Addresses.Select(a => a.ToString()));
            Assert.Equal(c["name"]!.GetValue<string>(), link.Name);
            Assert.Equal(c["kind"]!.GetValue<string>(), link.Kind);
            Assert.Equal(c["reencoded"]!.GetValue<string>(), link.Encode());
            Assert.NotNull(PairingLink.TryParse(input));
        }
        else
        {
            var e = Assert.Throws<InvalidPairingLinkException>(() => PairingLink.Parse(input));
            Assert.Equal(c["error"]!.GetValue<string>(), e.Message);
            Assert.Null(PairingLink.TryParse(input));
        }
    }

    [Fact]
    public void The_token_never_appears_in_the_string_form()
    {
        var link = new PairingLink("hub-1234-5678", new string('A', 43), "tok_SECRETSECRETSECRET", [new HubAddress("10.0.0.1", 1)], "n", HubKind.Relay);
        Assert.DoesNotContain("SECRET", link.ToString(), StringComparison.Ordinal);
        Assert.Throws<ArgumentException>(() => new PairingLink("h", "f", "t", [], "n", HubKind.Pc));
    }

    [Theory, MemberData(nameof(Addresses))]
    public void Addresses_parse_like_kotlin(string row)
    {
        var c = JsonNode.Parse(row)!.AsObject();
        var parsed = HubAddress.TryParse(c["input"]!.GetValue<string>());
        if (!c["ok"]!.GetValue<bool>())
        {
            Assert.Null(parsed);
            return;
        }
        Assert.NotNull(parsed);
        Assert.Equal(c["host"]!.GetValue<string>(), parsed.Host);
        Assert.Equal(c["port"]!.GetValue<int>(), parsed.Port);
        Assert.Equal(c["text"]!.GetValue<string>(), parsed.ToString());
        Assert.Equal(c["baseUrl"]!.GetValue<string>(), parsed.BaseUrl);
    }

    [Theory, MemberData(nameof(Versions))]
    public void Versions_order_like_kotlin(string row)
    {
        var c = JsonNode.Parse(row)!.AsObject();
        RecordVersion V(string n) => new(c[n]!["modifiedAt"]!.GetValue<long>(), c[n]!["deviceId"]!.GetValue<string>());

        Assert.Equal(c["compare"]!.GetValue<int>(), Math.Sign(V("a").CompareTo(V("b"))));
        Assert.Equal(c["compare"]!.GetValue<int>() > 0, V("a").IsNewerThan(V("b")));
        Assert.True(V("a").IsNewerThan(null));
    }

    [Theory, MemberData(nameof(QrCodes))]
    public void Qr_codes_match_zxing_module_for_module(string row)
    {
        var c = JsonNode.Parse(row)!.AsObject();
        var matrix = QrCode.Encode(c["text"]!.GetValue<string>());

        Assert.Equal(c["size"]!.GetValue<int>(), matrix.Size);
        var rows = c["rows"]!.AsArray().Select(r => r!.GetValue<string>()).ToList();
        for (var y = 0; y < matrix.Size; y++)
            Assert.Equal(rows[y], string.Concat(Enumerable.Range(0, matrix.Size).Select(x => matrix[x, y] ? '1' : '0')));
        Assert.False(matrix.IsDark(-1, 0));
        Assert.False(matrix.IsDark(matrix.Size, 0));
    }

    [Fact]
    public void Token_hashes_match_the_hub()
    {
        foreach (var n in Golden.Array("hashes"))
            Assert.Equal(n!["sha256Hex"]!.GetValue<string>(), SyncJson.Sha256Hex(n["text"]!.GetValue<string>()));
    }
}
