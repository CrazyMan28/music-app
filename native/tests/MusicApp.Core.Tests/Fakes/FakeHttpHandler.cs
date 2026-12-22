using System.Net;
using System.Net.Http.Headers;
using System.Web;

namespace MusicApp.Core.Tests.Fakes;

/// <summary>
/// Serves byte arrays by URL like YouTube's media servers: a <c>range=from-to</c> query parameter answers
/// 200 with that slice, a Range header answers 206. Can hold requests until released, fail with a status
/// code, answer server errors a few times, or drop the connection part-way. Never touches the network.
/// Files and errors are keyed by the URL without the <c>range</c> and <c>hl</c> query parameters.
/// </summary>
public sealed class FakeHttpHandler : HttpMessageHandler
{
    private readonly Lock _gate = new();
    public Dictionary<string, byte[]> Files { get; } = new();
    public Dictionary<string, HttpStatusCode> Errors { get; } = new();
    /// <summary>Ignore Range and always answer 200 with the whole file.</summary>
    public bool IgnoreRange { get; set; }
    /// <summary>Don't send Content-Length.</summary>
    public bool HideLength { get; set; }
    /// <summary>When set, every request waits for it before answering.</summary>
    public TaskCompletionSource? Gate { get; set; }
    /// <summary>When false, a held request notices cancellation only once the gate opens (a slow socket).</summary>
    public bool CancelWhileHeld { get; set; } = true;
    /// <summary>The next this-many requests answer 503.</summary>
    public int ServerErrorsFirst { get; set; }
    /// <summary>When set, the next response body breaks with an IOException after this many bytes.</summary>
    public int? DropNextBodyAfter { get; set; }
    /// <summary>When set, the next response body sends this many bytes, then never sends more (only cancellation ends the read).</summary>
    public int? StallNextBodyAfter { get; set; }
    /// <summary>ETags by file key; a request whose If-Range names another ETag gets the whole file (200).</summary>
    public Dictionary<string, string> ETags { get; } = new();
    /// <summary>Raised as a request arrives (before the gate).</summary>
    public event Action<HttpRequestMessage>? RequestArrived;

    /// <param name="Url">The full URL as requested.</param>
    /// <param name="QueryRange">The <c>range=</c> query parameter, if any.</param>
    public sealed record Request(string Url, RangeHeaderValue? Range, (long From, long To)? QueryRange, string? Hl, string? UserAgent, string? Origin);

    public List<Request> Requests { get; } = [];
    public int RequestCount { get { lock (_gate) return Requests.Count; } }

    protected override async Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken ct)
    {
        var uri = request.RequestUri!;
        var query = HttpUtility.ParseQueryString(uri.Query);
        (long, long)? queryRange = query["range"] is { } r && r.Split('-') is [var f, var t] ? (long.Parse(f), long.Parse(t)) : null;
        var hl = query["hl"];
        query.Remove("range");
        query.Remove("hl");
        var key = new UriBuilder(uri) { Query = query.ToString() }.Uri.ToString();
        var seen = new Request(uri.ToString(), request.Headers.Range, queryRange, hl,
            request.Headers.UserAgent.ToString() is { Length: > 0 } ua ? ua : null,
            request.Headers.TryGetValues("Origin", out var origin) ? origin.Single() : null);
        lock (_gate) Requests.Add(seen);
        RequestArrived?.Invoke(request);
        if (Gate is { } gate) await (CancelWhileHeld ? gate.Task.WaitAsync(ct) : gate.Task);
        ct.ThrowIfCancellationRequested();

        lock (_gate)
        {
            if (ServerErrorsFirst > 0)
            {
                ServerErrorsFirst--;
                return new HttpResponseMessage(HttpStatusCode.ServiceUnavailable) { RequestMessage = request };
            }
        }
        if (Errors.TryGetValue(key, out var code)) return new HttpResponseMessage(code) { RequestMessage = request };
        if (!Files.TryGetValue(key, out var data)) return new HttpResponseMessage(HttpStatusCode.NotFound) { RequestMessage = request };

        HttpResponseMessage response;
        if (queryRange is var (from, to) && !IgnoreRange)
        {
            response = new HttpResponseMessage(HttpStatusCode.OK) { Content = Body(Slice(data, from, to)) };
        }
        else if (request.Headers.Range?.Ranges.FirstOrDefault() is { } range && !IgnoreRange
            && (request.Headers.IfRange?.EntityTag is not { } ifRange || ETags.GetValueOrDefault(key) == ifRange.Tag))
        {
            var start = range.From!.Value;
            var end = Math.Min(range.To ?? data.Length - 1, data.Length - 1);
            response = new HttpResponseMessage(HttpStatusCode.PartialContent) { Content = Body(Slice(data, start, end)) };
            response.Content.Headers.ContentRange = new ContentRangeHeaderValue(start, Math.Max(start, end), data.Length);
        }
        else
        {
            response = new HttpResponseMessage(HttpStatusCode.OK) { Content = Body(data) };
        }
        if (ETags.TryGetValue(key, out var etag)) response.Headers.ETag = new EntityTagHeaderValue(etag);
        response.RequestMessage = request;
        return response;
    }

    private static byte[] Slice(byte[] data, long from, long to)
    {
        to = Math.Min(to, data.Length - 1);
        return from > to ? [] : data[(int)from..(int)(to + 1)];
    }

    private HttpContent Body(byte[] data)
    {
        int? dropAfter, stallAfter;
        lock (_gate)
        {
            dropAfter = DropNextBodyAfter;
            DropNextBodyAfter = null;
            stallAfter = StallNextBodyAfter;
            StallNextBodyAfter = null;
        }
        if (stallAfter is { } stall)
        {
            var stalling = new StreamContent(new StallingStream(data, stall));
            stalling.Headers.ContentLength = data.Length;
            return stalling;
        }
        HttpContent content = dropAfter is { } n ? new StreamContent(new DroppingStream(data, n))
            : HideLength ? new StreamContent(new NoLengthStream(data))
            : new ByteArrayContent(data);
        if (HideLength) content.Headers.ContentLength = null;
        else if (dropAfter is not null) content.Headers.ContentLength = data.Length;
        return content;
    }

    /// <summary>A stream that won't tell its length, so HttpClient can't either.</summary>
    private sealed class NoLengthStream(byte[] data) : MemoryStream(data)
    {
        public override bool CanSeek => false;
    }

    /// <summary>The connection breaks after <paramref name="limit"/> bytes.</summary>
    private sealed class DroppingStream(byte[] data, int limit) : Stream
    {
        private int _position;
        public override bool CanRead => true;
        public override bool CanSeek => false;
        public override bool CanWrite => false;
        public override long Length => throw new NotSupportedException();
        public override long Position { get => _position; set => throw new NotSupportedException(); }
        public override void Flush() { }
        public override long Seek(long offset, SeekOrigin origin) => throw new NotSupportedException();
        public override void SetLength(long value) => throw new NotSupportedException();
        public override void Write(byte[] buffer, int offset, int count) => throw new NotSupportedException();

        public override int Read(byte[] buffer, int offset, int count)
        {
            if (_position >= limit) throw new IOException("The connection was reset.");
            var n = Math.Min(count, Math.Min(limit, data.Length) - _position);
            Array.Copy(data, _position, buffer, offset, n);
            _position += n;
            return n;
        }

        public override Task<int> ReadAsync(byte[] buffer, int offset, int count, CancellationToken ct) => Task.FromResult(Read(buffer, offset, count));

        public override ValueTask<int> ReadAsync(Memory<byte> buffer, CancellationToken ct = default)
        {
            var array = new byte[buffer.Length];
            var n = Read(array, 0, array.Length);
            array.AsSpan(0, n).CopyTo(buffer.Span);
            return ValueTask.FromResult(n);
        }
    }

    /// <summary>Sends <paramref name="limit"/> bytes, then waits forever for more (a stalled connection).</summary>
    private sealed class StallingStream(byte[] data, int limit) : Stream
    {
        private int _position;
        public override bool CanRead => true;
        public override bool CanSeek => false;
        public override bool CanWrite => false;
        public override long Length => throw new NotSupportedException();
        public override long Position { get => _position; set => throw new NotSupportedException(); }
        public override void Flush() { }
        public override long Seek(long offset, SeekOrigin origin) => throw new NotSupportedException();
        public override void SetLength(long value) => throw new NotSupportedException();
        public override void Write(byte[] buffer, int offset, int count) => throw new NotSupportedException();
        public override int Read(byte[] buffer, int offset, int count) => throw new NotSupportedException("async only");

        public override async ValueTask<int> ReadAsync(Memory<byte> buffer, CancellationToken ct = default)
        {
            if (_position >= limit) await Task.Delay(Timeout.Infinite, ct);
            var n = Math.Min(buffer.Length, Math.Min(limit, data.Length) - _position);
            data.AsSpan(_position, n).CopyTo(buffer.Span);
            _position += n;
            return n;
        }
    }
}
