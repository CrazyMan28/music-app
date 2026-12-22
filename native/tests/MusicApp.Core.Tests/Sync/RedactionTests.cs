using MusicApp.Core.Sync;

namespace MusicApp.Core.Tests.Sync;

/// <summary>A pairing code lets a device read the whole library: it must never end up in a log line.</summary>
public sealed class RedactionTests
{
    private static readonly PairingOffer Offer = new("musicapp://pair?v=1&t=SECRETTOKEN123", QrCode.Encode("x"), 1_700_000_000_000, "SECRETTOKEN123");

    [Fact]
    public void A_pairing_offer_prints_without_its_link_or_token()
    {
        var text = Offer.ToString();
        Assert.DoesNotContain("SECRETTOKEN123", text, StringComparison.Ordinal);
        Assert.Contains("1700000000000", text, StringComparison.Ordinal);
    }

    [Fact]
    public void Host_state_and_sync_status_print_without_the_code_on_screen()
    {
        var host = new HostState { Running = true, Port = 8443, Offer = Offer };
        var status = new SyncStatus { Host = host };
        Assert.DoesNotContain("SECRETTOKEN123", host.ToString(), StringComparison.Ordinal);
        Assert.DoesNotContain("SECRETTOKEN123", status.ToString(), StringComparison.Ordinal);
        Assert.Contains("8443", status.ToString(), StringComparison.Ordinal);
    }
}
