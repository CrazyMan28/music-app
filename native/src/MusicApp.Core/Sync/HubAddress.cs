using System.Globalization;
using System.Text.RegularExpressions;

namespace MusicApp.Core.Sync;

/// <summary>A <c>host:port</c> a hub can be reached on: a LAN IP, a Tailscale 100.x address, a MagicDNS or public name.</summary>
public sealed partial record HubAddress
{
    public HubAddress(string host, int port)
    {
        if (port is < 1 or > 65535) throw new ArgumentException("Port out of range", nameof(port));
        if (string.IsNullOrEmpty(host)) throw new ArgumentException("Empty host", nameof(host));
        Host = host;
        Port = port;
    }

    public string Host { get; }
    public int Port { get; }

    private bool IsIpv6 => Host.Contains(':', StringComparison.Ordinal);

    private string HostPart => IsIpv6 ? $"[{Host}]" : Host;

    /// <summary>The base URL; IPv6 literals are bracketed as URLs require.</summary>
    public string BaseUrl => $"https://{HostPart}:{Port.ToString(CultureInfo.InvariantCulture)}";

    public override string ToString() => $"{HostPart}:{Port.ToString(CultureInfo.InvariantCulture)}";

    [GeneratedRegex(@"\A[A-Za-z0-9]([A-Za-z0-9.-]{0,251}[A-Za-z0-9])?\z")]
    private static partial Regex Hostname();

    [GeneratedRegex(@"\A[0-9A-Fa-f:.]{2,45}\z")]
    private static partial Regex Ipv6();

    /// <summary>Parses <c>host:port</c> or <c>[ipv6]:port</c>, or returns null (HubAddress.parseOrNull).</summary>
    public static HubAddress? TryParse(string text)
    {
        var value = text.Trim();
        if (value.StartsWith('['))
        {
            var close = value.IndexOf(']', StringComparison.Ordinal);
            if (close < 0 || close + 1 >= value.Length || value[close + 1] != ':') return null;
            var host6 = value[1..close];
            if (ParsePort(value[(close + 2)..]) is not { } port6) return null;
            if (!Ipv6().IsMatch(host6) || !host6.Contains(':', StringComparison.Ordinal)) return null;
            return Create(host6, port6);
        }
        var colon = value.LastIndexOf(':');
        if (colon <= 0) return null;
        var host = value[..colon];
        if (ParsePort(value[(colon + 1)..]) is not { } port) return null;
        if (!Hostname().IsMatch(host)) return null;
        return Create(host, port);
    }

    /// <summary>Kotlin's toIntOrNull: an optional sign and ASCII digits, nothing else.</summary>
    private static int? ParsePort(string s) =>
        int.TryParse(s, NumberStyles.AllowLeadingSign, CultureInfo.InvariantCulture, out var p) ? p : null;

    private static HubAddress? Create(string host, int port) => port is < 1 or > 65535 || host.Length == 0 ? null : new HubAddress(host, port);
}
