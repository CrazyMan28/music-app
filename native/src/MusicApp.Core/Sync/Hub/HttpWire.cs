using System.Globalization;
using System.Text;

namespace MusicApp.Core.Sync.Hub;

/// <summary>An HTTP/1.1 request as the hub's small server reads it. Header names are case-insensitive.</summary>
internal sealed class HubRequest
{
    public required string Method { get; init; }
    public required string Path { get; init; }
    public required IReadOnlyDictionary<string, string> Query { get; init; }
    public required IReadOnlyDictionary<string, string> Headers { get; init; }
    public required Stream Body { get; init; }
    public required bool HasBody { get; init; }
    public long? ContentLength { get; init; }
    public required string RemoteAddress { get; init; }
    public bool KeepAlive { get; init; }

    public string? Header(string name) => Headers.TryGetValue(name, out var v) ? v : null;
}

/// <summary>Thrown for a request line or headers the server cannot read; the connection is closed.</summary>
internal sealed class MalformedRequestException(string message) : IOException(message);

/// <summary>Reads requests off a connection: request line and headers, then a Content-Length or chunked body.</summary>
internal sealed class HttpReader(Stream stream)
{
    private const int MaxHead = 32 * 1024;
    private readonly byte[] _buffer = new byte[16 * 1024];
    private int _start;
    private int _end;

    /// <summary>The next request's head, or null when the peer closed the connection between requests.</summary>
    public async Task<(string Method, string Target, string Version, Dictionary<string, string> Headers)?> ReadHeadAsync(CancellationToken ct)
    {
        var head = new MemoryStream();
        var matched = 0; // how much of "\r\n\r\n" was seen
        while (true)
        {
            if (_start == _end)
            {
                var read = await stream.ReadAsync(_buffer, ct).ConfigureAwait(false);
                if (read == 0)
                {
                    if (head.Length == 0) return null;
                    throw new MalformedRequestException("Connection closed mid-request");
                }
                _start = 0;
                _end = read;
            }
            var b = _buffer[_start++];
            head.WriteByte(b);
            if (head.Length > MaxHead) throw new MalformedRequestException("Request head too large");
            matched = b switch
            {
                (byte)'\r' => matched is 0 or 2 ? matched + 1 : 1,
                (byte)'\n' => matched is 1 or 3 ? matched + 1 : 0,
                _ => 0,
            };
            if (head.Length == 2 && matched == 2) { head.SetLength(0); matched = 0; continue; } // stray CRLF before a request
            if (matched == 4) break;
        }
        var lines = Encoding.Latin1.GetString(head.GetBuffer(), 0, (int)head.Length - 4).Split("\r\n");
        var parts = lines[0].Split(' ');
        if (parts.Length != 3 || !parts[2].StartsWith("HTTP/1.", StringComparison.Ordinal)) throw new MalformedRequestException("Bad request line");
        var headers = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
        foreach (var line in lines.Skip(1))
        {
            var colon = line.IndexOf(':', StringComparison.Ordinal);
            if (colon <= 0) throw new MalformedRequestException("Bad header");
            var name = line[..colon].Trim();
            var value = line[(colon + 1)..].Trim();
            headers[name] = headers.TryGetValue(name, out var existing) ? existing + ", " + value : value;
        }
        return (parts[0], parts[1], parts[2], headers);
    }

    /// <summary>Reads into <paramref name="destination"/>, using buffered bytes first.</summary>
    public async ValueTask<int> ReadAsync(Memory<byte> destination, CancellationToken ct)
    {
        if (_start < _end)
        {
            var n = Math.Min(destination.Length, _end - _start);
            _buffer.AsMemory(_start, n).CopyTo(destination);
            _start += n;
            return n;
        }
        return await stream.ReadAsync(destination, ct).ConfigureAwait(false);
    }

    public async Task<string> ReadLineAsync(CancellationToken ct)
    {
        var sb = new StringBuilder();
        var one = new byte[1];
        while (true)
        {
            if (await ReadAsync(one, ct).ConfigureAwait(false) == 0) throw new MalformedRequestException("Connection closed in a chunk header");
            if (one[0] == '\n') return sb.ToString().TrimEnd('\r');
            if (sb.Length > 1024) throw new MalformedRequestException("Chunk header too long");
            sb.Append((char)one[0]);
        }
    }
}

/// <summary>A request body: exactly Content-Length bytes, or the chunked encoding decoded.</summary>
internal sealed class BodyStream : Stream
{
    private readonly HttpReader _reader;
    private readonly bool _chunked;
    private long _remaining; // in the current chunk, or of the whole body
    private bool _done;

    public BodyStream(HttpReader reader, long? contentLength, bool chunked)
    {
        _reader = reader;
        _chunked = chunked;
        _remaining = chunked ? 0 : contentLength ?? 0;
        _done = !chunked && _remaining == 0;
    }

    /// <summary>True once the whole body has been read, so the connection can carry another request.</summary>
    public bool Completed => _done;

    public override async ValueTask<int> ReadAsync(Memory<byte> buffer, CancellationToken cancellationToken = default)
    {
        if (_done || buffer.Length == 0) return 0;
        if (_chunked && _remaining == 0)
        {
            var line = await _reader.ReadLineAsync(cancellationToken).ConfigureAwait(false);
            var size = line.Split(';')[0].Trim();
            if (!long.TryParse(size, NumberStyles.AllowHexSpecifier, CultureInfo.InvariantCulture, out _remaining) || _remaining < 0)
                throw new MalformedRequestException("Bad chunk size");
            if (_remaining == 0)
            {
                while ((await _reader.ReadLineAsync(cancellationToken).ConfigureAwait(false)).Length > 0) { } // trailers
                _done = true;
                return 0;
            }
        }
        var want = (int)Math.Min(buffer.Length, _remaining);
        var read = await _reader.ReadAsync(buffer[..want], cancellationToken).ConfigureAwait(false);
        if (read == 0) throw new IOException("The connection closed before the body ended");
        _remaining -= read;
        if (_remaining == 0)
        {
            if (_chunked) await _reader.ReadLineAsync(cancellationToken).ConfigureAwait(false); // the CRLF after a chunk
            else _done = true;
        }
        return read;
    }

    public override Task<int> ReadAsync(byte[] buffer, int offset, int count, CancellationToken cancellationToken) =>
        ReadAsync(buffer.AsMemory(offset, count), cancellationToken).AsTask();

    public override int Read(byte[] buffer, int offset, int count) => ReadAsync(buffer, offset, count, CancellationToken.None).GetAwaiter().GetResult();
    public override bool CanRead => true;
    public override bool CanSeek => false;
    public override bool CanWrite => false;
    public override long Length => throw new NotSupportedException();
    public override long Position { get => throw new NotSupportedException(); set => throw new NotSupportedException(); }
    public override void Flush() { }
    public override long Seek(long offset, SeekOrigin origin) => throw new NotSupportedException();
    public override void SetLength(long value) => throw new NotSupportedException();
    public override void Write(byte[] buffer, int offset, int count) => throw new NotSupportedException();
}

/// <summary>What the server answers: a status, headers, and a body of known length (bytes or part of a file).</summary>
internal sealed class HubResponse
{
    public required int Status { get; init; }
    public Dictionary<string, string> Headers { get; } = new(StringComparer.OrdinalIgnoreCase);
    public byte[]? Body { get; init; }
    public (string File, long Offset, long Length)? FileBody { get; init; }

    /// <summary>Close the connection afterwards (the request body was not read to the end).</summary>
    public bool Close { get; set; }

    public long BodyLength => Body?.LongLength ?? FileBody?.Length ?? 0;

    public static HubResponse Json(int status, System.Text.Json.Nodes.JsonObject json)
    {
        var r = new HubResponse { Status = status, Body = Encoding.UTF8.GetBytes(SyncJson.Print(json)) };
        r.Headers["Content-Type"] = "application/json; charset=UTF-8";
        return r;
    }

    public static HubResponse Error(int status, string code, string message) => Json(status, new ApiError(code, message).ToJson());

    public static string Reason(int status) => status switch
    {
        200 => "OK", 204 => "No Content", 206 => "Partial Content", 400 => "Bad Request", 401 => "Unauthorized", 404 => "Not Found",
        408 => "Request Timeout", 411 => "Length Required", 413 => "Payload Too Large", 416 => "Range Not Satisfiable", 422 => "Unprocessable Entity",
        429 => "Too Many Requests", 500 => "Internal Server Error", _ => "Status",
    };
}
