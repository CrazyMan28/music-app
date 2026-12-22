using System.Security.Cryptography;
using System.Security.Cryptography.Pkcs;
using System.Security.Cryptography.X509Certificates;
using System.Text;

namespace MusicApp.Core.Sync.Hub;

/// <summary>
/// A hub's TLS identity: a self-signed ECDSA P-256 certificate and its key, generated once and kept in
/// a PKCS#12 file (HubIdentity.kt). Devices pin <see cref="Fingerprint"/>, so the files the old PC app
/// left in <c>&lt;data&gt;/hub/identity/</c> are reused as they are: a phone paired with it stays paired.
/// Replacing the identity (deleting the files) means every device must pair again.
/// </summary>
public sealed class HubIdentity : IDisposable
{
    /// <summary>The keystore entry name the Kotlin hub uses (its PKCS#12 friendlyName).</summary>
    public const string Alias = "musicapp-hub";
    private const string KeyStoreFile = "identity.p12";
    private const string PasswordFile = "identity.pass";
    private const int TenYearsDays = 3650;
    private const string FriendlyNameOid = "1.2.840.113549.1.9.20";

    private HubIdentity(X509Certificate2 certificate) => Certificate = certificate;

    /// <summary>The certificate with its private key.</summary>
    public X509Certificate2 Certificate { get; }

    public string Fingerprint => PinnedTls.FingerprintOf(Certificate.RawData);

    public static HubIdentity Generate(string commonName = "MusicApp Hub", DateTimeOffset? now = null, int validityDays = TenYearsDays)
    {
        var (cert, _) = Create(commonName, now ?? DateTimeOffset.UtcNow, validityDays, null);
        return new HubIdentity(cert);
    }

    /// <summary>
    /// Loads the identity in <paramref name="directory"/>, creating and saving a new one the first time.
    /// A damaged or half-present identity is an error rather than something to replace: replacing it
    /// would quietly unpair every device.
    /// </summary>
    public static HubIdentity LoadOrCreate(string directory, string commonName = "MusicApp Hub")
    {
        var keyStore = Path.Combine(directory, KeyStoreFile);
        var passwordFile = Path.Combine(directory, PasswordFile);
        if (File.Exists(keyStore) && File.Exists(passwordFile))
        {
            var password = File.ReadAllText(passwordFile).Trim();
            var cert = X509CertificateLoader.LoadPkcs12(File.ReadAllBytes(keyStore), password, KeyFlags());
            if (!cert.HasPrivateKey)
            {
                cert.Dispose();
                throw new CryptographicException($"The hub identity in {keyStore} has no private key");
            }
            return new HubIdentity(cert);
        }
        if (File.Exists(keyStore) || File.Exists(passwordFile))
            throw new InvalidOperationException(
                $"The hub identity in {directory} is incomplete; restore both {KeyStoreFile} and {PasswordFile} or delete both to start over");

        var newPassword = PinnedTls.Base64Url(RandomNumberGenerator.GetBytes(24));
        var (created, p12) = Create(commonName, DateTimeOffset.UtcNow, TenYearsDays, newPassword);
        OwnerOnlyFiles.CreateDirectory(directory);
        // The password goes first so a crash never leaves a keystore nobody can open.
        OwnerOnlyFiles.Write(passwordFile, Encoding.UTF8.GetBytes(newPassword));
        OwnerOnlyFiles.Write(keyStore, p12!);
        created.Dispose();
        // Reload from the file, so the key is the one SslStream will use from now on (on Windows a persisted one).
        return LoadOrCreate(directory, commonName);
    }

    private static X509KeyStorageFlags KeyFlags() =>
        // Schannel cannot use an ephemeral key; elsewhere keep it out of any store.
        OperatingSystem.IsWindows() ? X509KeyStorageFlags.UserKeySet : X509KeyStorageFlags.EphemeralKeySet;

    private static (X509Certificate2 Cert, byte[]? Pkcs12) Create(string commonName, DateTimeOffset notBefore, int validityDays, string? password)
    {
        using var key = ECDsa.Create(ECCurve.NamedCurves.nistP256);
        var request = new CertificateRequest(new X500DistinguishedName("CN=" + commonName), key, HashAlgorithmName.SHA256);
        using var signed = request.CreateSelfSigned(notBefore.UtcDateTime, notBefore.AddDays(validityDays).UtcDateTime);
        if (password == null)
        {
            // Round-trip through PKCS#12 so the key is usable for TLS on every platform.
            var bytes = signed.Export(X509ContentType.Pkcs12, "x");
            return (X509CertificateLoader.LoadPkcs12(bytes, "x", KeyFlags()), null);
        }
        return (X509CertificateLoader.LoadCertificate(signed.RawData), BuildPkcs12(signed, key, password));
    }

    /// <summary>A PKCS#12 a JDK keystore reads as entry <see cref="Alias"/>: key and certificate tied by localKeyId and named by friendlyName.</summary>
    private static byte[] BuildPkcs12(X509Certificate2 cert, ECDsa key, string password)
    {
        var pbe = new PbeParameters(PbeEncryptionAlgorithm.Aes256Cbc, HashAlgorithmName.SHA256, 10_000);
        var localKeyId = new Pkcs9LocalKeyId(SHA1.HashData(cert.RawData));
        var friendlyName = new Pkcs9AttributeObject(new Oid(FriendlyNameOid), BmpString(Alias));

        var keys = new Pkcs12SafeContents();
        var keyBag = keys.AddShroudedKey(key, password, pbe);
        keyBag.Attributes.Add(localKeyId);
        keyBag.Attributes.Add(friendlyName);

        var certs = new Pkcs12SafeContents();
        var certBag = certs.AddCertificate(X509CertificateLoader.LoadCertificate(cert.RawData));
        certBag.Attributes.Add(localKeyId);
        certBag.Attributes.Add(friendlyName);

        var builder = new Pkcs12Builder();
        builder.AddSafeContentsEncrypted(certs, password, pbe);
        builder.AddSafeContentsUnencrypted(keys);
        builder.SealWithMac(password, HashAlgorithmName.SHA256, 10_000);
        return builder.Encode();
    }

    private static byte[] BmpString(string value)
    {
        var content = Encoding.BigEndianUnicode.GetBytes(value);
        return [0x1E, (byte)content.Length, .. content];
    }

    public void Dispose() => Certificate.Dispose();
}
