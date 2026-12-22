using System.Net.Security;
using System.Security.Cryptography;
using System.Security.Cryptography.Pkcs;
using System.Security.Cryptography.X509Certificates;
using MusicApp.Core.Sync;
using MusicApp.Core.Sync.Hub;
using MusicApp.Core.Tests.Support;

namespace MusicApp.Core.Tests.Sync;

public sealed class HubIdentityTests
{
    [Fact]
    public void A_fingerprint_is_the_base64url_sha256_of_the_certificate()
    {
        var der = "not really a certificate"u8.ToArray();
        var expected = Convert.ToBase64String(SHA256.HashData(der)).TrimEnd('=').Replace('+', '-').Replace('/', '_');
        Assert.Equal(expected, PinnedTls.FingerprintOf(der));
        Assert.Equal(43, expected.Length);
    }

    [Fact]
    public void A_new_identity_is_a_self_signed_p256_certificate_valid_for_ten_years()
    {
        using var identity = HubIdentity.Generate("Test Hub");
        var cert = identity.Certificate;
        Assert.True(cert.HasPrivateKey);
        using var key = cert.GetECDsaPublicKey();
        Assert.NotNull(key);
        Assert.Equal(256, key.KeySize);
        Assert.Equal("CN=Test Hub", cert.Subject);
        Assert.Equal(cert.Subject, cert.Issuer);
        Assert.InRange((cert.NotAfter - cert.NotBefore).TotalDays, 3649, 3651);
        Assert.Equal(PinnedTls.FingerprintOf(cert.RawData), identity.Fingerprint);
    }

    [Fact]
    public void The_identity_is_created_once_owner_only_and_reloaded_unchanged()
    {
        using var temp = new TempDir();
        var dir = Path.Combine(temp.Path, "hub", "identity");
        string fingerprint;
        using (var first = HubIdentity.LoadOrCreate(dir)) fingerprint = first.Fingerprint;
        using (var again = HubIdentity.LoadOrCreate(dir))
        {
            Assert.Equal(fingerprint, again.Fingerprint);
            Assert.True(again.Certificate.HasPrivateKey);
        }
        Assert.True(File.Exists(Path.Combine(dir, "identity.p12")));
        Assert.True(File.Exists(Path.Combine(dir, "identity.pass")));
        if (!OperatingSystem.IsWindows())
        {
            Assert.Equal(UnixFileMode.UserRead | UnixFileMode.UserWrite | UnixFileMode.UserExecute, File.GetUnixFileMode(dir));
            Assert.Equal(UnixFileMode.UserRead | UnixFileMode.UserWrite, File.GetUnixFileMode(Path.Combine(dir, "identity.p12")));
            Assert.Equal(UnixFileMode.UserRead | UnixFileMode.UserWrite, File.GetUnixFileMode(Path.Combine(dir, "identity.pass")));
        }
    }

    [Fact]
    public void The_keystore_names_its_entry_like_the_kotlin_hub_so_either_can_read_it()
    {
        using var temp = new TempDir();
        using (HubIdentity.LoadOrCreate(temp.Path)) { }
        var password = File.ReadAllText(Path.Combine(temp.Path, "identity.pass")).Trim();
        var info = Pkcs12Info.Decode(File.ReadAllBytes(Path.Combine(temp.Path, "identity.p12")), out _);
        Assert.True(info.VerifyMac(password));
        var names = new List<string>();
        foreach (var safe in info.AuthenticatedSafe)
        {
            if (safe.ConfidentialityMode == Pkcs12ConfidentialityMode.Password) safe.Decrypt(password);
            foreach (var bag in safe.GetBags())
                foreach (var attribute in bag.Attributes)
                    if (attribute.Oid.Value == "1.2.840.113549.1.9.20")
                        names.Add(System.Text.Encoding.BigEndianUnicode.GetString(attribute.Values[0].RawData[2..]));
        }
        Assert.Equal(["musicapp-hub", "musicapp-hub"], names);
    }

    [Fact]
    public void A_damaged_or_half_present_identity_is_an_error_not_silently_replaced()
    {
        using var temp = new TempDir();
        File.WriteAllText(Path.Combine(temp.Path, "identity.pass"), "secret");
        Assert.Throws<InvalidOperationException>(() => HubIdentity.LoadOrCreate(temp.Path));
        File.WriteAllBytes(Path.Combine(temp.Path, "identity.p12"), [1, 2, 3]);
        Assert.ThrowsAny<CryptographicException>(() => HubIdentity.LoadOrCreate(temp.Path));
    }

    [Fact]
    public void The_pin_accepts_exactly_the_pinned_certificate()
    {
        using var a = HubIdentity.Generate();
        using var b = HubIdentity.Generate();
        var validate = PinnedTls.Validator(a.Fingerprint);
        Assert.True(validate(this, a.Certificate, null, SslPolicyErrors.RemoteCertificateChainErrors | SslPolicyErrors.RemoteCertificateNameMismatch));
        Assert.False(validate(this, b.Certificate, null, SslPolicyErrors.None));
        Assert.False(validate(this, null, null, SslPolicyErrors.RemoteCertificateNotAvailable));
        Assert.Throws<ArgumentException>(() => PinnedTls.Validator("short"));
        Assert.Throws<ArgumentException>(() => PinnedTls.Validator(new string('*', 43)));
    }

    [Fact]
    public void Owner_only_files_are_never_readable_by_others()
    {
        if (OperatingSystem.IsWindows()) return;
        using var temp = new TempDir();
        var file = Path.Combine(temp.Path, "a", "b", "secret");
        OwnerOnlyFiles.Write(file, [1, 2, 3]);
        OwnerOnlyFiles.Write(file, [4]);
        Assert.Equal([4], File.ReadAllBytes(file));
        Assert.Equal(UnixFileMode.UserRead | UnixFileMode.UserWrite, File.GetUnixFileMode(file));
        Assert.Equal(UnixFileMode.UserRead | UnixFileMode.UserWrite | UnixFileMode.UserExecute, File.GetUnixFileMode(Path.Combine(temp.Path, "a")));
    }

    [Fact]
    public void A_certificate_from_a_pem_round_trips_its_fingerprint()
    {
        using var a = HubIdentity.Generate();
        using var copy = X509CertificateLoader.LoadCertificate(a.Certificate.RawData);
        Assert.Equal(a.Fingerprint, PinnedTls.FingerprintOf(copy.RawData));
    }
}
