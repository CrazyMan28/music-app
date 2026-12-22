using System.Net;
using System.Net.Http.Headers;

namespace MusicApp.Core.Tests.Fakes;

/// <summary>
/// Serves byte arrays by URL, honouring Range headers (206), and can hold requests until released,
/// fail with a status code, or stop the body part-way. Never touches the network.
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
    /// <summary>Raised as a request arrives (before the gate).</summary>
    public event Action<HttpRequestMessage>? RequestArrived;

    public List<(string Url, RangeHeaderValue? Range)> Requests { get; } = [];
    public int RequestCount { get { lock (_gate) return Requests.Count; } }

    protected override async Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken ct)
    {
        var url = request.RequestUri!.ToString();
        lock (_gate) Requests.Add((url, request.Headers.Range));
        RequestArrived?.Invoke(request);
        if (Gate is { } gate) await (CancelWhileHeld ? gate.Task.WaitAsync(ct) : gate.Task);
        ct.ThrowIfCancellationRequested();

        if (Errors.TryGetValue(url, out var code)) return new HttpResponseMessage(code) { RequestMessage = request };
        if (!Files.TryGetValue(url, out var data)) return new HttpResponseMessage(HttpStatusCode.NotFound) { RequestMessage = request };

        var range = request.Headers.Range?.Ranges.FirstOrDefault();
        HttpResponseMessage response;
        if (range is null || IgnoreRange)
        {
            response = new HttpResponseMessage(HttpStatusCode.OK) { Content = Body(data) };
        }
        else
        {
            var from = (int)range.From!.Value;
            var to = (int)Math.Min(range.To ?? data.Length - 1, data.Length - 1);
            var slice = from > to ? [] : data[from..(to + 1)];
            response = new HttpResponseMessage(HttpStatusCode.PartialContent) { Content = Body(slice) };
            response.Content.Headers.ContentRange = new ContentRangeHeaderValue(from, Math.Max(from, to), data.Length);
        }
        response.RequestMessage = request;
        return response;
    }

    private HttpContent Body(byte[] data)
    {
        HttpContent content = HideLength ? new StreamContent(new NoLengthStream(data)) : new ByteArrayContent(data);
        if (HideLength) content.Headers.ContentLength = null;
        return content;
    }

    /// <summary>A stream that won't tell its length, so HttpClient can't either.</summary>
    private sealed class NoLengthStream(byte[] data) : MemoryStream(data)
    {
        public override bool CanSeek => false;
    }
}
