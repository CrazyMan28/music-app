using System.Globalization;
using System.Text;
using System.Text.RegularExpressions;

namespace MusicApp.Core.Sync;

/// <summary>Why a pasted or scanned code was rejected, in words fit to show the user.</summary>
public sealed class InvalidPairingLinkException(string message) : ArgumentException(message);

/// <summary>
/// What the QR code on the host (and the copyable link) carries:
/// <c>musicapp://pair?v=1&amp;hub=&lt;id&gt;&amp;fp=&lt;tls fingerprint&gt;&amp;t=&lt;one-time token&gt;&amp;a=&lt;host:port&gt;...&amp;n=&lt;name&gt;&amp;k=pc|relay</c>.
/// A secret until used or expired: <see cref="Token"/> pairs a new device. A port of PairingLink.kt,
/// including its exact error messages and Java URLEncoder/URLDecoder behaviour.
/// </summary>
public sealed partial class PairingLink
{
    private const string Prefix = "musicapp://pair?";
    private const int MaxName = 64;

    public PairingLink(string hubId, string fingerprint, string token, IReadOnlyList<HubAddress> addresses, string name, string kind)
    {
        if (addresses.Count is < 1 or > SyncProtocol.MaxPairingAddresses)
            throw new ArgumentException($"A link needs 1 to {SyncProtocol.MaxPairingAddresses} addresses", nameof(addresses));
        HubId = hubId;
        Fingerprint = fingerprint;
        Token = token;
        Addresses = addresses;
        Name = name;
        Kind = kind;
    }

    public string HubId { get; }
    /// <summary>base64url SHA-256 of the hub's TLS certificate.</summary>
    public string Fingerprint { get; }
    public string Token { get; }
    public IReadOnlyList<HubAddress> Addresses { get; }
    public string Name { get; }
    public string Kind { get; }

    public string Encode()
    {
        var sb = new StringBuilder("musicapp://pair?v=").Append(SyncProtocol.PairingLinkVersion.ToString(CultureInfo.InvariantCulture));
        Param(sb, "hub", HubId);
        Param(sb, "fp", Fingerprint);
        Param(sb, "t", Token);
        foreach (var a in Addresses) Param(sb, "a", a.ToString());
        Param(sb, "n", Name);
        Param(sb, "k", Kind);
        return sb.ToString();
    }

    /// <summary>The token is a credential, so it never appears here.</summary>
    public override string ToString() =>
        $"PairingLink(hubId={HubId}, fingerprint={Fingerprint}, token=<redacted>, addresses=[{string.Join(", ", Addresses)}], name={Name}, kind={Kind})";

    private static void Param(StringBuilder sb, string key, string value) => sb.Append('&').Append(key).Append('=').Append(JavaUrlEncode(value));

    [GeneratedRegex(@"\A[A-Za-z0-9-]{8,64}\z")]
    private static partial Regex HubIdPattern();

    [GeneratedRegex(@"\A[A-Za-z0-9_-]{43}\z")]
    private static partial Regex FingerprintPattern();

    [GeneratedRegex(@"\A[A-Za-z0-9_-]{16,128}\z")]
    private static partial Regex TokenPattern();

    public static PairingLink? TryParse(string text)
    {
        try { return Parse(text); } catch (InvalidPairingLinkException) { return null; }
    }

    /// <exception cref="InvalidPairingLinkException">With a message for the user.</exception>
    public static PairingLink Parse(string text)
    {
        const string damaged = "The pairing code is damaged.";
        var trimmed = KotlinTrim(text);
        if (!trimmed.StartsWith(Prefix, StringComparison.OrdinalIgnoreCase))
            throw new InvalidPairingLinkException("That is not a MusicApp pairing code.");

        var parameters = new Dictionary<string, List<string>>(StringComparer.Ordinal);
        foreach (var pair in trimmed[Prefix.Length..].Split('&'))
        {
            if (pair.Length == 0) continue;
            var eq = pair.IndexOf('=', StringComparison.Ordinal);
            if (eq <= 0) throw new InvalidPairingLinkException(damaged);
            var value = JavaUrlDecode(pair[(eq + 1)..]) ?? throw new InvalidPairingLinkException(damaged);
            var key = pair[..eq];
            if (!parameters.TryGetValue(key, out var list)) parameters[key] = list = [];
            list.Add(value);
        }

        string Single(string key) =>
            parameters.TryGetValue(key, out var v) && v.Count == 1 ? v[0] : throw new InvalidPairingLinkException($"The pairing code is missing its \"{key}\" part.");

        if (!int.TryParse(Single("v"), NumberStyles.AllowLeadingSign, CultureInfo.InvariantCulture, out var version))
            throw new InvalidPairingLinkException(damaged);
        if (version > SyncProtocol.PairingLinkVersion)
            throw new InvalidPairingLinkException("This code is from a newer version of MusicApp. Update the app and try again.");
        if (version < 1) throw new InvalidPairingLinkException(damaged);

        var hubId = Single("hub");
        if (!HubIdPattern().IsMatch(hubId)) throw new InvalidPairingLinkException(damaged);
        var fingerprint = Single("fp");
        if (!FingerprintPattern().IsMatch(fingerprint)) throw new InvalidPairingLinkException(damaged);
        var token = Single("t");
        if (!TokenPattern().IsMatch(token)) throw new InvalidPairingLinkException(damaged);
        var kind = Single("k");
        if (!HubKind.IsValid(kind)) throw new InvalidPairingLinkException(damaged);
        var name = KotlinTake(KotlinTrim(Single("n")), MaxName);
        if (name.Length == 0) throw new InvalidPairingLinkException(damaged);

        var raw = parameters.TryGetValue("a", out var a) ? a : [];
        if (raw.Count == 0 || raw.Count > SyncProtocol.MaxPairingAddresses)
            throw new InvalidPairingLinkException("The pairing code has no usable address.");
        var addresses = raw.Select(x => HubAddress.TryParse(x) ?? throw new InvalidPairingLinkException("The pairing code has an invalid address.")).ToList();
        return new PairingLink(hubId, fingerprint, token, addresses, name, kind);
    }

    /// <summary>Kotlin's String.trim(): strips every char that is whitespace by Char.isWhitespace.</summary>
    private static string KotlinTrim(string s) => s.Trim();

    /// <summary>Kotlin's take(n) counts UTF-16 units, as C# does.</summary>
    private static string KotlinTake(string s, int n) => s.Length <= n ? s : s[..n];

    /// <summary>java.net.URLEncoder.encode(value, UTF_8): keeps A-Z a-z 0-9 . - * _, turns space into '+', %XX (upper-case) for the rest.</summary>
    internal static string JavaUrlEncode(string value)
    {
        var sb = new StringBuilder(value.Length);
        foreach (var b in Encoding.UTF8.GetBytes(value))
        {
            var c = (char)b;
            if (char.IsAsciiLetterOrDigit(c) || c is '.' or '-' or '*' or '_') sb.Append(c);
            else if (c == ' ') sb.Append('+');
            else sb.Append('%').Append(b.ToString("X2", CultureInfo.InvariantCulture));
        }
        return sb.ToString();
    }

    /// <summary>java.net.URLDecoder.decode(value, UTF_8): '+' is a space, %XX a byte; null where Java throws (a bad or cut-off escape).</summary>
    internal static string? JavaUrlDecode(string value)
    {
        var sb = new StringBuilder(value.Length);
        var i = 0;
        while (i < value.Length)
        {
            var c = value[i];
            if (c == '+')
            {
                sb.Append(' ');
                i++;
            }
            else if (c == '%')
            {
                // Java decodes a run of consecutive %XX escapes as one UTF-8 byte sequence.
                var bytes = new List<byte>();
                while (i < value.Length && value[i] == '%')
                {
                    if (i + 2 >= value.Length) return null;
                    if (!byte.TryParse(value.AsSpan(i + 1, 2), NumberStyles.AllowHexSpecifier, CultureInfo.InvariantCulture, out var b)) return null;
                    bytes.Add(b);
                    i += 3;
                }
                sb.Append(Encoding.UTF8.GetString(bytes.ToArray()));
            }
            else
            {
                sb.Append(c);
                i++;
            }
        }
        return sb.ToString();
    }
}
