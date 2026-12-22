using System.Diagnostics;
using System.Net;
using System.Net.NetworkInformation;
using System.Net.Sockets;
using System.Text.Json;
using System.Text.Json.Nodes;

namespace MusicApp.Core.Sync.Hub;

/// <summary>What the host knows about one network interface; a plain value so selection can be tested.</summary>
public sealed record NetInterface(string Name, bool IsUp, bool IsLoopback, IReadOnlyList<IPAddress> Addresses);

/// <summary>
/// The addresses a phone could reach this computer on, for the pairing link (NetworkAddresses.kt):
/// the Tailscale name and address first, then LAN addresses, at most four (it ends up in a QR code).
/// </summary>
public static class NetworkAddresses
{
    private static readonly string[] VirtualPrefixes = ["docker", "br-", "veth", "virbr", "vmnet", "vboxnet", "podman", "cni", "flannel", "cali", "lxc", "lxd"];

    public static IReadOnlyList<HubAddress> Detect(int port, Func<string?>? tailscale = null) =>
        Select(SystemInterfaces(), (tailscale ?? TailscaleDnsName)(), port);

    public static IReadOnlyList<HubAddress> Select(IEnumerable<NetInterface> interfaces, string? magicDnsName, int port)
    {
        var ips = interfaces
            .Where(i => i.IsUp && !i.IsLoopback && !VirtualPrefixes.Any(p => i.Name.StartsWith(p, StringComparison.OrdinalIgnoreCase)))
            .SelectMany(i => i.Addresses)
            .Where(a => a.AddressFamily == AddressFamily.InterNetwork && !IPAddress.IsLoopback(a) && !IsLinkLocal(a) && !a.Equals(IPAddress.Any) && !IsMulticast(a))
            .Select(a => a.ToString())
            .Distinct()
            .ToList();
        var candidates = new List<string>();
        if (!string.IsNullOrWhiteSpace(magicDnsName)) candidates.Add(magicDnsName);
        candidates.AddRange(ips.Where(IsTailscale));
        candidates.AddRange(ips.Where(IsPrivateLan));
        return candidates.Distinct().Take(SyncProtocol.MaxPairingAddresses)
            .Select(c => HubAddress.TryParse($"{c}:{port}")).OfType<HubAddress>().ToList();
    }

    private static bool IsLinkLocal(IPAddress a) => a.GetAddressBytes() is [169, 254, ..];
    private static bool IsMulticast(IPAddress a) => a.GetAddressBytes()[0] is >= 224 and <= 239;

    private static int[]? Octets(string ip)
    {
        var parts = ip.Split('.');
        var result = new int[parts.Length];
        for (var i = 0; i < parts.Length; i++)
            if (!int.TryParse(parts[i], System.Globalization.NumberStyles.AllowLeadingSign, System.Globalization.CultureInfo.InvariantCulture, out result[i])) return null;
        return result.Length == 4 ? result : null;
    }

    /// <summary>100.64.0.0/10, the carrier-grade NAT range Tailscale hands out.</summary>
    public static bool IsTailscale(string ip) => Octets(ip) is [100, >= 64 and <= 127, _, _];

    /// <summary>RFC 1918: 10/8, 172.16/12, 192.168/16.</summary>
    public static bool IsPrivateLan(string ip) => Octets(ip) is [10, _, _, _] or [172, >= 16 and <= 31, _, _] or [192, 168, _, _];

    private static List<NetInterface> SystemInterfaces()
    {
        try
        {
            return NetworkInterface.GetAllNetworkInterfaces().Select(n => new NetInterface(
                n.Name, n.OperationalStatus == OperationalStatus.Up, n.NetworkInterfaceType == NetworkInterfaceType.Loopback,
                n.GetIPProperties().UnicastAddresses.Select(u => u.Address).ToList())).ToList();
        }
        catch (Exception e) when (e is NetworkInformationException or PlatformNotSupportedException)
        {
            return [];
        }
    }

    /// <summary>
    /// The full path of <paramref name="name"/> on PATH (then, on Windows, the installer's folder), or null.
    /// Only absolute PATH entries count: starting a bare name lets Windows run a file of that name from
    /// the current folder, and a relative entry means the same.
    /// </summary>
    internal static string? FindExecutable(string name, string? path, bool windows, Func<string, bool> exists, string? programFiles)
    {
        var file = windows ? name + ".exe" : name;
        var folders = (path ?? "").Split(windows ? ';' : ':', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries)
            .Select(f => f.Trim('"'))
            .Where(f => windows ? IsWindowsAbsolute(f) : f.StartsWith('/'))
            .ToList();
        if (windows && !string.IsNullOrEmpty(programFiles)) folders.Add(programFiles.TrimEnd('\\') + "\\Tailscale");
        foreach (var folder in folders)
        {
            var candidate = windows ? folder.TrimEnd('\\') + "\\" + file : folder.TrimEnd('/') + "/" + file;
            if (exists(candidate)) return candidate;
        }
        return null;
    }

    private static bool IsWindowsAbsolute(string folder) =>
        (folder.Length >= 3 && char.IsAsciiLetter(folder[0]) && folder[1] == ':' && folder[2] is '\\' or '/') || folder.StartsWith(@"\\", StringComparison.Ordinal);

    private static string? TailscaleExecutable() =>
        FindExecutable("tailscale", Environment.GetEnvironmentVariable("PATH"), OperatingSystem.IsWindows(), File.Exists,
            OperatingSystem.IsWindows() ? Environment.GetFolderPath(Environment.SpecialFolder.ProgramFiles) : null);

    /// <summary>This machine's MagicDNS name if Tailscale runs; best effort with a short timeout.</summary>
    public static string? TailscaleDnsName()
    {
        try
        {
            if (TailscaleExecutable() is not { } tailscale) return null;
            using var process = Process.Start(new ProcessStartInfo(tailscale, "status --json")
            {
                RedirectStandardOutput = true, RedirectStandardError = true, RedirectStandardInput = true, UseShellExecute = false, CreateNoWindow = true,
            });
            if (process == null) return null;
            process.StandardInput.Close();
            var output = process.StandardOutput.ReadToEndAsync();
            if (!process.WaitForExit(1500))
            {
                try { process.Kill(entireProcessTree: true); } catch (InvalidOperationException) { }
                return null;
            }
            return process.ExitCode == 0 && output.Wait(500) ? ParseTailscaleDnsName(output.Result) : null;
        }
        catch (Exception e) when (e is System.ComponentModel.Win32Exception or InvalidOperationException or IOException)
        {
            return null;
        }
    }

    public static string? ParseTailscaleDnsName(string statusJson)
    {
        try
        {
            if (JsonNode.Parse(statusJson) is not JsonObject root || root["Self"] is not JsonObject self) return null;
            var name = self.GetString("DNSName")?.TrimEnd('.');
            return string.IsNullOrWhiteSpace(name) ? null : name;
        }
        catch (JsonException)
        {
            return null;
        }
    }
}
