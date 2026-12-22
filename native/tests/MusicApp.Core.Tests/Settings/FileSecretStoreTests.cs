using System.Text;
using MusicApp.Core.Platform;
using MusicApp.Core.Settings;
using MusicApp.Core.Tests.Support;

namespace MusicApp.Core.Tests.Settings;

public sealed class FileSecretStoreTests : IDisposable
{
    private readonly TempDir _dir = new();
    private string SecretsDir => Path.Combine(_dir.Path, "secrets");

    public void Dispose() => _dir.Dispose();

    /// <summary>Marks and reverses the bytes, so tests can tell protected data from plain text.</summary>
    private sealed class FakeProtector : ISecretProtector
    {
        private static readonly byte[] Mark = "FAKE:"u8.ToArray();
        public byte[] Protect(byte[] plain) => [.. Mark, .. plain.Reverse()];
        public byte[] Unprotect(byte[] stored) =>
            stored.AsSpan().StartsWith(Mark) ? stored[Mark.Length..].Reverse().ToArray() : throw new System.Security.Cryptography.CryptographicException("not mine");
    }

    private FileSecretStore NewStore() => new(SecretsDir, new FakeProtector());

    [Fact]
    public void A_secret_that_was_never_set_is_null() => Assert.Null(NewStore().Get("mistral_api_key"));

    [Fact]
    public void Secrets_are_kept_protected_on_disk_and_read_back_by_the_next_start()
    {
        NewStore().Set("mistral_api_key", "sk-very-secret");

        Assert.Equal("sk-very-secret", NewStore().Get("mistral_api_key"));
        var bytes = File.ReadAllBytes(Assert.Single(Directory.GetFiles(SecretsDir)));
        Assert.DoesNotContain("sk-very-secret", Encoding.UTF8.GetString(bytes), StringComparison.Ordinal);
        Assert.StartsWith("FAKE:", Encoding.UTF8.GetString(bytes), StringComparison.Ordinal);
    }

    [Fact]
    public void Setting_again_replaces_and_null_removes()
    {
        var store = NewStore();
        store.Set("discord_token", "one");
        store.Set("discord_token", "two");
        Assert.Equal("two", store.Get("discord_token"));

        store.Set("discord_token", null);

        Assert.Null(store.Get("discord_token"));
        Assert.Empty(Directory.GetFiles(SecretsDir));
        store.Set("discord_token", null); // removing a missing secret is fine
    }

    [Fact]
    public void Unicode_values_survive()
    {
        NewStore().Set("k", "pässwörd 🔑");

        Assert.Equal("pässwörd 🔑", NewStore().Get("k"));
    }

    [Theory]
    [InlineData("")]
    [InlineData("../escape")]
    [InlineData("a/b")]
    [InlineData("a\\b")]
    [InlineData("has space")]
    public void Names_that_are_not_plain_file_names_are_refused(string name)
    {
        var store = NewStore();

        Assert.Throws<ArgumentException>(() => store.Set(name, "x"));
        Assert.Throws<ArgumentException>(() => store.Get(name));
    }

    [Fact]
    public void A_secret_that_cannot_be_unprotected_reads_as_null()
    {
        Directory.CreateDirectory(SecretsDir);
        NewStore().Set("k", "v");
        File.WriteAllText(Assert.Single(Directory.GetFiles(SecretsDir)), "garbage");

        Assert.Null(NewStore().Get("k"));
    }

    [Fact]
    public async Task Concurrent_writes_are_all_kept()
    {
        var store = NewStore();

        await Task.WhenAll(Enumerable.Range(0, 40).Select(i => Task.Run(() => store.Set($"key{i}", $"value{i}"))));

        Assert.All(Enumerable.Range(0, 40), i => Assert.Equal($"value{i}", NewStore().Get($"key{i}")));
        Assert.Equal(40, Directory.GetFiles(SecretsDir).Length);
    }

    [Fact]
    public void On_linux_files_are_0600_and_the_folder_0700()
    {
        if (OperatingSystem.IsWindows()) return;
        Directory.CreateDirectory(SecretsDir, UnixFileMode.UserRead | UnixFileMode.UserWrite | UnixFileMode.UserExecute | UnixFileMode.GroupRead | UnixFileMode.GroupExecute | UnixFileMode.OtherRead | UnixFileMode.OtherExecute);

        var store = NewStore();
        store.Set("k", "v");
        store.Set("k", "w");

        Assert.Equal(UnixFileMode.UserRead | UnixFileMode.UserWrite | UnixFileMode.UserExecute, File.GetUnixFileMode(SecretsDir));
        Assert.Equal(UnixFileMode.UserRead | UnixFileMode.UserWrite, File.GetUnixFileMode(Assert.Single(Directory.GetFiles(SecretsDir))));
    }

    [Fact]
    public void A_new_secrets_folder_is_owner_only_on_linux()
    {
        if (OperatingSystem.IsWindows()) return;

        NewStore().Set("k", "v");

        Assert.Equal(UnixFileMode.UserRead | UnixFileMode.UserWrite | UnixFileMode.UserExecute, File.GetUnixFileMode(SecretsDir));
    }

    [Fact]
    public void This_machine_gets_dpapi_on_windows_and_the_owner_only_file_on_linux()
    {
        var store = FileSecretStore.ForThisMachine(new AppPaths(_dir.Path));

        Assert.IsType(OperatingSystem.IsWindows() ? typeof(DpapiSecretProtector) : typeof(OwnerOnlyFileProtector), store.Protector);
        store.Set("k", "round trip");
        Assert.Equal("round trip", FileSecretStore.ForThisMachine(new AppPaths(_dir.Path)).Get("k"));
        Assert.StartsWith(Path.Combine(_dir.Path, "secrets"), Directory.GetFiles(Path.Combine(_dir.Path, "secrets")).Single(), StringComparison.Ordinal);
    }

    [Fact]
    public void Dpapi_round_trips_on_windows_and_is_refused_elsewhere()
    {
        if (OperatingSystem.IsWindows())
        {
            var p = new DpapiSecretProtector();
            var stored = p.Protect("secret"u8.ToArray());
            Assert.NotEqual("secret"u8.ToArray(), stored);
            Assert.Equal("secret"u8.ToArray(), p.Unprotect(stored));
        }
        else
        {
            Assert.Throws<PlatformNotSupportedException>(() => new DpapiSecretProtector());
        }
    }
}
