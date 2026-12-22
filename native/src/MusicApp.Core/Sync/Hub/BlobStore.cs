using System.Security.Cryptography;

namespace MusicApp.Core.Sync.Hub;

/// <summary>How an upload ended.</summary>
public enum PutResult
{
    Stored,
    /// <summary>The bytes do not hash to what the client promised. Nothing was stored.</summary>
    HashMismatch,
    /// <summary>More bytes than announced or allowed. Nothing was stored.</summary>
    TooLarge,
    /// <summary>Fewer bytes than announced (a cut-off upload). Nothing was stored.</summary>
    Incomplete,
}

/// <summary>
/// Audio files stored as <c>&lt;videoId&gt;.&lt;ext&gt;</c> in one folder (BlobStore.kt). On a PC that
/// hosts sync this is the app's own music folder, whose files use the same names. Names arrive off the
/// network, so <see cref="FileFor"/> only returns a plain file inside the folder; an upload becomes
/// visible only once complete and verified, by an atomic rename from a hidden temp file.
/// </summary>
public sealed class BlobStore
{
    private const int Buffer = 64 * 1024;
    private const string PartMarker = ".part-";
    private static readonly TimeSpan StalePart = TimeSpan.FromDays(1);

    private readonly HubStore _store;
    private readonly long _maxBytes;

    public BlobStore(string directory, HubStore store, long maxBytes = SyncProtocol.MaxBlobBytes)
    {
        Directory = Path.GetFullPath(directory);
        _store = store;
        _maxBytes = maxBytes;
        // A new folder is private; an existing one (the app's music folder) is left alone.
        OwnerOnlyFiles.CreateDirectory(Directory);
        var cutoff = DateTime.UtcNow - StalePart;
        foreach (var f in System.IO.Directory.EnumerateFiles(Directory, "." + "*"))
        {
            var name = Path.GetFileName(f);
            if (!name.StartsWith('.') || !name.Contains(PartMarker, StringComparison.Ordinal)) continue;
            try { if (File.GetLastWriteTimeUtc(f) < cutoff) File.Delete(f); } catch (IOException) { } catch (UnauthorizedAccessException) { }
        }
    }

    public string Directory { get; }

    /// <summary>The file for a valid blob name, or null for any name that is not a plain <c>&lt;videoId&gt;.&lt;ext&gt;</c>.</summary>
    public string? FileFor(string name) => BlobNames.Parse(name) != null ? Path.Combine(Directory, name) : null;

    public bool Exists(string name) => FileFor(name) is { } f && File.Exists(f);

    public long? Size(string name) => FileFor(name) is { } f && File.Exists(f) ? new FileInfo(f).Length : null;

    /// <summary>The SHA-256 (lower-case hex) of a stored file, or null; cached by (size, modification time).</summary>
    public string? Sha256(string name)
    {
        if (FileFor(name) is not { } file || !File.Exists(file)) return null;
        var info = new FileInfo(file);
        var bytes = info.Length;
        var mtime = MtimeMs(info);
        if (_store.CachedBlobHash(name, bytes, mtime) is { } cached) return cached;
        string sha;
        using (var input = File.OpenRead(file)) sha = Convert.ToHexStringLower(SHA256.HashData(input));
        _store.CacheBlobHash(name, bytes, mtime, sha);
        return sha;
    }

    /// <summary>Java's File.lastModified(): epoch milliseconds.</summary>
    internal static long MtimeMs(FileInfo info) => new DateTimeOffset(info.LastWriteTimeUtc).ToUnixTimeMilliseconds();

    public bool Delete(string name)
    {
        if (FileFor(name) is not { } file) return false;
        _store.ForgetBlobHash(name);
        if (!File.Exists(file)) return false;
        File.Delete(file);
        return true;
    }

    /// <summary>Starts an upload: <see cref="Upload.Write"/>, then <see cref="Upload.Commit"/>; always dispose it. Null for an invalid name.</summary>
    public Upload? BeginUpload(string name) =>
        FileFor(name) is { } target ? new Upload(this, name, target, Path.Combine(Directory, $".{name}{PartMarker}{Guid.NewGuid()}")) : null;

    /// <summary>A whole upload from a stream (tests and tools).</summary>
    public PutResult Put(string name, string expectedSha256, long declaredBytes, Stream input)
    {
        using var upload = BeginUpload(name) ?? throw new ArgumentException("Invalid blob name", nameof(name));
        var buffer = new byte[Buffer];
        int read;
        while ((read = input.Read(buffer, 0, buffer.Length)) > 0)
            if (!upload.Write(buffer, 0, read)) return PutResult.TooLarge;
        return upload.Commit(expectedSha256, declaredBytes);
    }

    public sealed class Upload : IDisposable
    {
        private readonly BlobStore _owner;
        private readonly string _name;
        private readonly string _target;
        private readonly string _part;
        private readonly IncrementalHash _digest = IncrementalHash.CreateHash(HashAlgorithmName.SHA256);
        private readonly FileStream _out;
        private long _received;
        private bool _finished;

        internal Upload(BlobStore owner, string name, string target, string part)
        {
            _owner = owner;
            _name = name;
            _target = target;
            _part = part;
            _out = new FileStream(part, FileMode.CreateNew, FileAccess.Write, FileShare.None);
        }

        /// <summary>False once the upload exceeds what the hub allows; the caller stops and answers 413.</summary>
        public bool Write(byte[] buffer, int offset, int count)
        {
            _received += count;
            if (_received > _owner._maxBytes) return false;
            _digest.AppendData(buffer, offset, count);
            _out.Write(buffer, offset, count);
            return true;
        }

        public PutResult Commit(string expectedSha256, long declaredBytes)
        {
            if (_finished) throw new InvalidOperationException("Upload already finished");
            _finished = true;
            _out.Flush(flushToDisk: true);
            _out.Dispose();
            var actual = Convert.ToHexStringLower(_digest.GetHashAndReset());
            var result = _received > declaredBytes ? PutResult.TooLarge
                : _received < declaredBytes ? PutResult.Incomplete
                : !actual.Equals(expectedSha256, StringComparison.OrdinalIgnoreCase) ? PutResult.HashMismatch
                : PutResult.Stored;
            if (result == PutResult.Stored)
            {
                File.Move(_part, _target, overwrite: true);
                _owner._store.ForgetBlobHash(_name); // the cached hash described the file just replaced
            }
            else
            {
                File.Delete(_part);
            }
            return result;
        }

        public void Dispose()
        {
            _digest.Dispose();
            if (_finished) return;
            _finished = true;
            _out.Dispose();
            try { File.Delete(_part); } catch (IOException) { } catch (UnauthorizedAccessException) { }
        }
    }
}
