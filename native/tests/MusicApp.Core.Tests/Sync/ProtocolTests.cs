using MusicApp.Core.Sync;

namespace MusicApp.Core.Tests.Sync;

public sealed class ProtocolTests
{
    [Fact]
    public void Future_timestamps_are_clamped_but_past_ones_are_left_alone()
    {
        const long now = 1_000_000;
        const long limit = now + SyncProtocol.MaxFutureSkewMs;
        Assert.Equal(limit, RecordVersion.ClampModifiedAt(now + 10 * SyncProtocol.MaxFutureSkewMs, now));
        Assert.Equal(limit, RecordVersion.ClampModifiedAt(limit, now));
        Assert.Equal(500, RecordVersion.ClampModifiedAt(500, now));
        Assert.Equal(0, RecordVersion.ClampModifiedAt(-5, now));
    }

    [Fact]
    public void The_record_clock_follows_the_wall_clock_and_never_goes_back()
    {
        long wall = 1_000;
        var clock = new RecordClock(() => wall);
        Assert.Equal(1_000, clock.Next());
        Assert.Equal(1_001, clock.Next()); // same millisecond: still strictly increasing
        wall = 500; // the wall clock jumps back
        Assert.Equal(1_002, clock.Next());
        clock.Observe(9_000); // a remote record from a clock far ahead
        Assert.Equal(9_001, clock.Next());
        clock.Observe(10);
        Assert.Equal(9_001, clock.Floor);
        Assert.Equal(51, new RecordClock(() => 3, initialFloor: 50).Next());
    }

    [Fact]
    public void Record_keys_join_and_split_with_the_unit_separator()
    {
        Assert.Equal("a\u001Fb", RecordKeys.Join("a", "b"));
        Assert.Equal(["a", "b", ""], RecordKeys.Split("a\u001Fb\u001F"));
        Assert.Throws<ArgumentException>(() => RecordKeys.Join("a\u001F", "b"));
        Assert.Throws<ArgumentException>(() => RecordKeys.Join());
    }

    [Theory]
    [InlineData("dQw4w9WgXcQ.m4a", "dQw4w9WgXcQ", "m4a")]
    [InlineData("abc_-1.webm", "abc_-1", "webm")]
    [InlineData("../etc.passwd", null, null)]
    [InlineData("short.m4a", null, null)]
    [InlineData("dQw4w9WgXcQ.M4A", null, null)]
    [InlineData("dQw4w9WgXcQ", null, null)]
    [InlineData(".m4a", null, null)]
    [InlineData("dQw4w9WgXcQ.m4a\n", null, null)]
    [InlineData("dQw4w9WgXcQ.a", null, null)]
    public void Blob_names_are_validated_hard(string name, string? videoId, string? ext)
    {
        var parsed = BlobNames.Parse(name);
        if (videoId == null) Assert.Null(parsed);
        else Assert.Equal((videoId, ext!), parsed);
    }

    [Fact]
    public void Blob_names_build_only_from_safe_parts()
    {
        Assert.Equal("dQw4w9WgXcQ.m4a", BlobNames.Of("dQw4w9WgXcQ", "m4a"));
        Assert.Throws<ArgumentException>(() => BlobNames.Of("../x/../y", "m4a"));
        Assert.True(BlobNames.IsValidSha256(new string('a', 64)));
        Assert.False(BlobNames.IsValidSha256(new string('A', 64)));
        Assert.False(BlobNames.IsValidSha256(new string('a', 64) + "\n"));
    }

    [Fact]
    public void Ipv6_hosts_are_bracketed_in_urls()
    {
        var a = new HubAddress("fd7a:115c::1", 8443);
        Assert.Equal("https://[fd7a:115c::1]:8443", a.BaseUrl);
        Assert.Equal("[fd7a:115c::1]:8443", a.ToString());
        Assert.Equal(a, HubAddress.TryParse(a.ToString()));
        Assert.Throws<ArgumentException>(() => new HubAddress("h", 0));
        Assert.Throws<ArgumentException>(() => new HubAddress("", 1));
    }

    [Fact]
    public void Pairing_links_round_trip()
    {
        var link = new PairingLink("hub-1234-5678", new string('A', 43), "tok_ABCDEFGHIJKLMNOP", [new HubAddress("10.0.0.1", 8443)], "Ünï & co", HubKind.Pc);
        var back = PairingLink.Parse(" " + link.Encode() + "\n");
        Assert.Equal(link.Encode(), back.Encode());
        Assert.DoesNotContain(' ', link.Encode());
    }

    [Fact]
    public void Qr_terminal_rendering_uses_half_blocks()
    {
        var text = QrCode.Encode("hello").ToTerminalString(quietZone: 0);
        Assert.Contains("\u001B[47;30m", text, StringComparison.Ordinal);
        Assert.Equal(11, text.Split('\n').Length); // 21 rows, two per line
    }
}
