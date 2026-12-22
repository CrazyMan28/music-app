using System.Net.Security;
using System.Security.Cryptography;
using System.Security.Cryptography.X509Certificates;

namespace MusicApp.Core.Sync;

/// <summary>
/// Trust by pinning instead of by certificate authority (PinnedTls.kt). The pairing link carries the
/// SHA-256 of the hub's certificate and the client accepts that certificate and nothing else. The
/// host name is deliberately not checked: the pin identifies the certificate itself, and the same hub
/// is reachable by IP, MagicDNS name or public name. Never use this for any server but a paired hub.
/// </summary>
public static class PinnedTls
{
    /// <summary>base64url (no padding) of the SHA-256 of the DER-encoded certificate.</summary>
    public static string FingerprintOf(byte[] der) => Base64Url(SHA256.HashData(der));

    /// <summary>A server-certificate check that accepts exactly the certificate with <paramref name="expectedFingerprint"/>.</summary>
    /// <exception cref="ArgumentException">The fingerprint is not a base64url SHA-256.</exception>
    public static RemoteCertificateValidationCallback Validator(string expectedFingerprint)
    {
        var expected = Decode(expectedFingerprint);
        return (_, certificate, _, _) =>
        {
            if (certificate == null) return false;
            var actual = SHA256.HashData(certificate.GetRawCertData());
            return CryptographicOperations.FixedTimeEquals(expected, actual);
        };
    }

    internal static string Base64Url(byte[] bytes) => Convert.ToBase64String(bytes).TrimEnd('=').Replace('+', '-').Replace('/', '_');

    private static byte[] Decode(string fingerprint)
    {
        if (fingerprint.Length != 43 || fingerprint.Any(c => !(char.IsAsciiLetterOrDigit(c) || c is '-' or '_')))
            throw new ArgumentException("Invalid certificate fingerprint", nameof(fingerprint));
        var b64 = fingerprint.Replace('-', '+').Replace('_', '/') + "=";
        try
        {
            var bytes = Convert.FromBase64String(b64);
            return bytes.Length == 32 ? bytes : throw new ArgumentException("A SHA-256 fingerprint is 32 bytes", nameof(fingerprint));
        }
        catch (FormatException e)
        {
            throw new ArgumentException("Invalid certificate fingerprint", nameof(fingerprint), e);
        }
    }

    /// <summary>The fingerprint of an X.509 certificate.</summary>
    public static string FingerprintOf(X509Certificate certificate) => FingerprintOf(certificate.GetRawCertData());
}
