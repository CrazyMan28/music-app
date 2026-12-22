using System.Globalization;
using System.Security.Cryptography;
using System.Text;

namespace MusicApp.Core.Sync.Engine;

/// <summary>
/// Reads the old PC app's encrypted secrets file (DesktopSecurePrefs): <c>secure_prefs.enc</c> is a
/// 12-byte IV followed by AES-GCM ciphertext and its 128-bit tag, under the SHA-256 of the bytes of
/// <c>secure_prefs.key</c>; the plaintext is a <c>java.util.Properties</c> file. Never writes.
/// </summary>
public static class LegacySecurePrefs
{
    public const string ConnectionKey = "sync_connection";
    public const string CursorKey = "sync_cursor";

    /// <summary>The old app's secrets, or null when there are none or they cannot be read.</summary>
    public static IReadOnlyDictionary<string, string>? Read(string secretsDirectory)
    {
        try
        {
            var keyFile = Path.Combine(secretsDirectory, "secure_prefs.key");
            var dataFile = Path.Combine(secretsDirectory, "secure_prefs.enc");
            if (!File.Exists(keyFile) || !File.Exists(dataFile)) return null;
            var key = SHA256.HashData(File.ReadAllBytes(keyFile));
            var data = File.ReadAllBytes(dataFile);
            const int ivLength = 12, tagLength = 16;
            if (data.Length < ivLength + tagLength) return null;
            var plain = new byte[data.Length - ivLength - tagLength];
            using (var aes = new AesGcm(key, tagLength))
                aes.Decrypt(data.AsSpan(0, ivLength), data.AsSpan(ivLength, plain.Length), data.AsSpan(data.Length - tagLength), plain);
            // Properties.store writes ISO 8859-1, everything else as \uXXXX escapes.
            return ParseProperties(Encoding.Latin1.GetString(plain));
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException or CryptographicException or ArgumentException)
        {
            return null;
        }
    }

    /// <summary>Parses the <c>java.util.Properties.load</c> format: comments, continuations, separators and escapes.</summary>
    public static Dictionary<string, string> ParseProperties(string text)
    {
        var result = new Dictionary<string, string>(StringComparer.Ordinal);
        foreach (var logical in LogicalLines(text))
        {
            var i = 0;
            while (i < logical.Length && IsWhite(logical[i])) i++;
            if (i == logical.Length || logical[i] is '#' or '!') continue;
            var keyStart = i;
            var escaped = false;
            for (; i < logical.Length; i++)
            {
                var c = logical[i];
                if (escaped) { escaped = false; continue; }
                if (c == '\\') { escaped = true; continue; }
                if (c is '=' or ':' || IsWhite(c)) break;
            }
            var key = Unescape(logical[keyStart..i]);
            while (i < logical.Length && IsWhite(logical[i])) i++;
            if (i < logical.Length && logical[i] is '=' or ':') i++;
            while (i < logical.Length && IsWhite(logical[i])) i++;
            result[key] = Unescape(logical[i..]);
        }
        return result;
    }

    private static bool IsWhite(char c) => c is ' ' or '\t' or '\f';

    /// <summary>Joins lines that end in an odd number of backslashes, dropping the next line's leading white space.</summary>
    private static IEnumerable<string> LogicalLines(string text)
    {
        var lines = text.Replace("\r\n", "\n", StringComparison.Ordinal).Replace('\r', '\n').Split('\n');
        var current = new StringBuilder();
        var continuing = false;
        foreach (var raw in lines)
        {
            var line = raw;
            if (continuing) line = line.TrimStart(' ', '\t', '\f');
            else if (line.TrimStart(' ', '\t', '\f') is { Length: > 0 } t && t[0] is '#' or '!')
            {
                yield return t;
                continue;
            }
            var slashes = 0;
            for (var j = line.Length - 1; j >= 0 && line[j] == '\\'; j--) slashes++;
            if (slashes % 2 == 1)
            {
                current.Append(line, 0, line.Length - 1);
                continuing = true;
                continue;
            }
            current.Append(line);
            yield return current.ToString();
            current.Clear();
            continuing = false;
        }
        if (current.Length > 0) yield return current.ToString();
    }

    private static string Unescape(string s)
    {
        var sb = new StringBuilder(s.Length);
        for (var i = 0; i < s.Length; i++)
        {
            var c = s[i];
            if (c != '\\' || i + 1 >= s.Length)
            {
                sb.Append(c);
                continue;
            }
            c = s[++i];
            switch (c)
            {
                case 't': sb.Append('\t'); break;
                case 'n': sb.Append('\n'); break;
                case 'r': sb.Append('\r'); break;
                case 'f': sb.Append('\f'); break;
                case 'u' when i + 4 < s.Length && int.TryParse(s.AsSpan(i + 1, 4), NumberStyles.HexNumber, CultureInfo.InvariantCulture, out var code):
                    sb.Append((char)code);
                    i += 4;
                    break;
                default: sb.Append(c); break;
            }
        }
        return sb.ToString();
    }
}

/// <summary>
/// Sync credentials in the app's secret store (DPAPI on Windows, an owner-only file on Linux). The
/// first time, a pairing the old PC app made is imported, so the PC carries on with the same hub.
/// </summary>
public sealed class SecretSyncCredentialStore : ISyncCredentialStore
{
    public const string ConnectionSecret = "sync.connection";
    public const string CursorSecret = "sync.cursor";
    public const string ImportedSecret = "sync.legacy-imported";

    private readonly Settings.ISecretStore _secrets;

    public SecretSyncCredentialStore(Settings.ISecretStore secrets, string? legacySecretsDirectory)
    {
        _secrets = secrets;
        if (legacySecretsDirectory == null || _secrets.Get(ImportedSecret) != null) return;
        if (LegacySecurePrefs.Read(legacySecretsDirectory) is { } legacy && _secrets.Get(ConnectionSecret) == null
            && legacy.TryGetValue(LegacySecurePrefs.ConnectionKey, out var connection) && HubConnection.FromJson(connection) != null)
        {
            _secrets.Set(ConnectionSecret, connection);
            _secrets.Set(CursorSecret, legacy.TryGetValue(LegacySecurePrefs.CursorKey, out var cursor) ? cursor : null);
        }
        _secrets.Set(ImportedSecret, "1");
    }

    public string? ConnectionJson
    {
        get => _secrets.Get(ConnectionSecret);
        set => _secrets.Set(ConnectionSecret, value);
    }

    public string? CursorJson
    {
        get => _secrets.Get(CursorSecret);
        set => _secrets.Set(CursorSecret, value);
    }
}
