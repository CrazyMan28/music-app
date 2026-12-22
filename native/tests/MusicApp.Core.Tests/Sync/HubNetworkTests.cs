using System.Net;
using MusicApp.Core.Sync;
using MusicApp.Core.Sync.Hub;

namespace MusicApp.Core.Tests.Sync;

/// <summary>Ports of FailureRateLimiterTest.kt and NetworkAddressesTest.kt.</summary>
public sealed class HubNetworkTests
{
    [Fact]
    public void The_rate_limit_applies_per_address_after_the_maximum_and_lifts_as_failures_age()
    {
        long now = 0;
        var limiter = new FailureRateLimiter(maxFailures: 3, windowMs: 1_000, now: () => now);
        Assert.False(limiter.IsLimited("a"));
        for (var i = 0; i < 3; i++) { limiter.RecordFailure("a"); now += 100; }
        Assert.True(limiter.IsLimited("a"));
        Assert.False(limiter.IsLimited("b"));
        // failures at 0, 100, 200; now 300: the one at 0 ages out at 1000 -> (0 + 1000 - 300)/1000 + 1 = 1
        Assert.Equal(1, limiter.RetryAfterSeconds("a"));
        now = 1_000;
        Assert.False(limiter.IsLimited("a"));
        Assert.Equal(0, limiter.RetryAfterSeconds("a"));
        now = 5_000;
        Assert.False(limiter.IsLimited("a"));
    }

    private static NetInterface Nic(string name, params string[] ips) => new(name, true, false, ips.Select(IPAddress.Parse).ToList());

    [Fact]
    public void Tailscale_comes_first_then_the_lan_and_virtual_or_dead_interfaces_are_ignored()
    {
        var list = NetworkAddresses.Select(
        [
            Nic("eth0", "192.168.1.20", "fe80::1", "8.8.8.8"),
            Nic("tailscale0", "100.101.102.103"),
            Nic("docker0", "172.17.0.1"),
            Nic("vethabc", "10.1.1.1"),
            new NetInterface("lo", true, true, [IPAddress.Loopback]),
            new NetInterface("wlan0", false, false, [IPAddress.Parse("10.0.0.5")]),
            Nic("eth1", "169.254.3.4", "192.168.1.20"),
        ], "laptop.tail1234.ts.net", 8443);
        Assert.Equal(["laptop.tail1234.ts.net:8443", "100.101.102.103:8443", "192.168.1.20:8443"], list.Select(a => a.ToString()));
    }

    [Fact]
    public void The_list_is_capped_at_four()
    {
        var list = NetworkAddresses.Select([Nic("eth0", "10.0.0.1", "10.0.0.2", "10.0.0.3", "10.0.0.4", "10.0.0.5")], " ", 1);
        Assert.Equal(4, list.Count);
        Assert.Empty(NetworkAddresses.Select([], null, 1));
    }

    [Theory]
    [InlineData("100.64.0.0", true, false)]
    [InlineData("100.127.255.255", true, false)]
    [InlineData("100.63.255.255", false, false)]
    [InlineData("100.128.0.0", false, false)]
    [InlineData("10.0.0.1", false, true)]
    [InlineData("172.16.0.1", false, true)]
    [InlineData("172.31.255.255", false, true)]
    [InlineData("172.32.0.1", false, false)]
    [InlineData("192.168.0.1", false, true)]
    [InlineData("192.169.0.1", false, false)]
    [InlineData("8.8.8.8", false, false)]
    public void Ranges_are_recognised(string ip, bool tailscale, bool lan)
    {
        Assert.Equal(tailscale, NetworkAddresses.IsTailscale(ip));
        Assert.Equal(lan, NetworkAddresses.IsPrivateLan(ip));
    }

    [Fact]
    public void The_magic_dns_name_is_read_from_tailscale_status_json()
    {
        Assert.Equal("laptop.tail1234.ts.net", NetworkAddresses.ParseTailscaleDnsName("""{"Self":{"DNSName":"laptop.tail1234.ts.net.","HostName":"laptop"}}"""));
        Assert.Null(NetworkAddresses.ParseTailscaleDnsName("""{"Self":{"DNSName":""}}"""));
        Assert.Null(NetworkAddresses.ParseTailscaleDnsName("garbage"));
        Assert.Null(NetworkAddresses.ParseTailscaleDnsName("""{"Self":5}"""));
    }

    [Fact]
    public void Detecting_this_machine_never_throws()
    {
        var list = NetworkAddresses.Detect(8443, tailscale: () => null);
        Assert.All(list, a => Assert.Equal(8443, a.Port));
    }
    [Fact]
    public void Tailscale_is_found_only_in_absolute_path_folders_never_the_current_one()
    {
        var files = new HashSet<string>(StringComparer.OrdinalIgnoreCase) { @"C:\Tools\tailscale.exe", @"tailscale.exe", @".\tailscale.exe", @"rel\tailscale.exe" };
        Assert.Equal(@"C:\Tools\tailscale.exe",
            NetworkAddresses.FindExecutable("tailscale", @";.;rel;C:\Tools", windows: true, files.Contains, programFiles: null));
        // A network share counts, quoted entries too.
        Assert.Equal(@"\\server\tools\tailscale.exe", NetworkAddresses.FindExecutable("tailscale", @"rel;""\\server\tools""", windows: true,
            f => f == @"\\server\tools\tailscale.exe", programFiles: null));
        // Only relative entries (which mean "wherever the app was started from"): not found.
        Assert.Null(NetworkAddresses.FindExecutable("tailscale", @";.;rel", windows: true, files.Contains, programFiles: null));
        // The installer's folder, when it is not on PATH.
        var installed = new HashSet<string>(StringComparer.OrdinalIgnoreCase) { @"C:\Program Files\Tailscale\tailscale.exe" };
        Assert.Equal(@"C:\Program Files\Tailscale\tailscale.exe",
            NetworkAddresses.FindExecutable("tailscale", "", windows: true, installed.Contains, programFiles: @"C:\Program Files"));
    }

    [Fact]
    public void On_linux_tailscale_is_looked_up_on_path_too()
    {
        var files = new HashSet<string>(StringComparer.Ordinal) { "/usr/bin/tailscale", "tailscale" };
        Assert.Equal("/usr/bin/tailscale", NetworkAddresses.FindExecutable("tailscale", ":.:/usr/local/bin:/usr/bin", windows: false, files.Contains, programFiles: null));
        Assert.Null(NetworkAddresses.FindExecutable("tailscale", ".:bin", windows: false, files.Contains, programFiles: null));
    }
}
