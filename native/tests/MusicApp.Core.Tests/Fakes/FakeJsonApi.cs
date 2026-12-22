using System.Net;
using System.Text;

namespace MusicApp.Core.Tests.Fakes;

/// <summary>
/// An HTTP API answered by <see cref="Handler"/>; records every request (method, URL, headers, body).
/// Never touches the network.
/// </summary>
public sealed class FakeJsonApi : HttpMessageHandler
{
    private readonly Lock _gate = new();

    public sealed record Request(HttpMethod Method, string Url, IReadOnlyDictionary<string, string> Headers, string Body)
    {
        public string Path => new Uri(Url).AbsolutePath;
    }

    /// <summary>Answers a request; throw to simulate a connection failure. Defaults to 404.</summary>
    public Func<Request, HttpResponseMessage> Handler { get; set; } = _ => new HttpResponseMessage(HttpStatusCode.NotFound);

    /// <summary>When set, every request waits for it (honouring cancellation) before answering.</summary>
    public TaskCompletionSource? Gate { get; set; }

    public List<Request> Requests { get; } = [];

    public static HttpResponseMessage Json(string json, HttpStatusCode code = HttpStatusCode.OK) =>
        new(code) { Content = new StringContent(json, Encoding.UTF8, "application/json") };

    /// <summary>A chat-completions answer whose message content is <paramref name="content"/>.</summary>
    public static HttpResponseMessage Completion(string content) =>
        Json("{\"choices\":[{\"message\":{\"role\":\"assistant\",\"content\":" + System.Text.Json.JsonSerializer.Serialize(content) + "},\"finish_reason\":\"stop\"}]}");

    protected override async Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken ct)
    {
        var headers = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
        foreach (var h in request.Headers) headers[h.Key] = string.Join(",", h.Value);
        var body = "";
        if (request.Content is { } content)
        {
            foreach (var h in content.Headers) headers[h.Key] = string.Join(",", h.Value);
            body = await content.ReadAsStringAsync(ct);
        }
        var seen = new Request(request.Method, request.RequestUri!.ToString(), headers, body);
        lock (_gate) Requests.Add(seen);
        if (Gate is { } gate) await gate.Task.WaitAsync(ct);
        ct.ThrowIfCancellationRequested();
        var response = Handler(seen);
        response.RequestMessage = request;
        return response;
    }
}
