using System.Diagnostics;
using System.Net;
using System.Net.Security;
using System.Net.Sockets;
using System.Text;
using MusicApp.Core.Sync;
using MusicApp.Core.Sync.Client;
using MusicApp.Core.Sync.Hub;
using MusicApp.Core.Tests.Support;

namespace MusicApp.Core.Tests.Sync;

/// <summary>A device on the LAN that holds connections open (stalled handshakes, trickled bodies) cannot lock others out.</summary>
public sealed class HubServerLimitsTests : IDisposable
{
    private readonly TempDir _dir = new();
    private readonly List<IDisposable> _held = [];
    private readonly HubHost _host;

    public HubServerLimitsTests()
    {
        _host = new HubHost(new HubConfig(_dir.File("hub"), "Test hub", HubKind.Pc, Port: 0, BindHost: "0.0.0.0", DetectAddresses: _ => []),
            now: null, limits: new HubServerLimits { SmallBodyDeadline = TimeSpan.FromSeconds(1), HandshakeTimeout = TimeSpan.FromSeconds(30) });
        _host.Start();
    }

    public void Dispose()
    {
        foreach (var h in _held) h.Dispose();
        _host.Dispose();
        _dir.Dispose();
    }

    /// <summary>A TCP connection from another loopback address, standing in for another device on the LAN.</summary>
    private TcpClient ConnectFrom(string source)
    {
        var client = new TcpClient(new IPEndPoint(IPAddress.Parse(source), 0));
        client.Connect(IPAddress.Loopback, _host.Port);
        _held.Add(client);
        return client;
    }

    private async Task<SslStream> TlsFromAsync(string source)
    {
        var tls = new SslStream(ConnectFrom(source).GetStream(), false);
        _held.Add(tls);
        await tls.AuthenticateAsClientAsync(new SslClientAuthenticationOptions { TargetHost = "musicapp-hub", RemoteCertificateValidationCallback = PinnedTls.Validator(_host.Fingerprint) });
        return tls;
    }

    private static async Task StartTricklingPairAsync(SslStream tls)
    {
        await tls.WriteAsync(Encoding.ASCII.GetBytes("POST /v1/pair HTTP/1.1\r\nHost: hub\r\nContent-Length: 10000\r\nContent-Type: application/json\r\n\r\n{"));
        await tls.FlushAsync();
    }

    private async Task<HubInfo> InfoAsync()
    {
        using var api = new HubApi($"https://127.0.0.1:{_host.Port}", _host.Fingerprint, connectTimeout: TimeSpan.FromSeconds(5), readTimeout: TimeSpan.FromSeconds(5));
        return await api.InfoAsync();
    }

    private static bool CanBindLoopbackAlias()
    {
        try
        {
            using var s = new Socket(AddressFamily.InterNetwork, SocketType.Stream, ProtocolType.Tcp);
            s.Bind(new IPEndPoint(IPAddress.Parse("127.0.0.2"), 0));
            return true;
        }
        catch (SocketException)
        {
            return false;
        }
    }

    [Fact]
    public async Task Sixty_four_trickling_pair_requests_and_stalled_handshakes_from_one_device_leave_room_for_others()
    {
        if (!CanBindLoopbackAlias()) return; // needs a second loopback address to play the second device
        var trickling = new List<SslStream>();
        for (var i = 0; i < 64; i++)
        {
            try
            {
                var tls = await TlsFromAsync("127.0.0.2");
                await StartTricklingPairAsync(tls);
                trickling.Add(tls);
            }
            catch (Exception e) when (e is IOException or System.Security.Authentication.AuthenticationException or SocketException)
            {
                // Refused once that device holds its share: exactly what should happen.
            }
        }
        for (var i = 0; i < 64; i++) ConnectFrom("127.0.0.3"); // TCP only: the handshake never starts

        // Keep the trickles going while another device asks.
        using var stop = new CancellationTokenSource();
        var trickle = Task.Run(async () =>
        {
            while (!stop.IsCancellationRequested)
            {
                foreach (var t in trickling)
                {
                    try { await t.WriteAsync(" "u8.ToArray()); await t.FlushAsync(); } catch (Exception e) when (e is IOException or ObjectDisposedException or NotSupportedException or InvalidOperationException) { }
                }
                await Task.Delay(100);
            }
        });
        try
        {
            var info = await InfoAsync();
            Assert.Equal(_host.HubId, info.HubId);
        }
        finally
        {
            await stop.CancelAsync();
            await trickle;
        }
    }

    [Fact]
    public async Task A_trickled_pairing_body_is_cut_off_at_its_deadline_even_while_bytes_keep_coming()
    {
        var tls = await TlsFromAsync("127.0.0.1");
        await StartTricklingPairAsync(tls);
        var watch = Stopwatch.StartNew();
        var buffer = new byte[1024];
        var closed = false;
        var read = tls.ReadAsync(buffer).AsTask();
        while (watch.Elapsed < TimeSpan.FromSeconds(10))
        {
            if (await Task.WhenAny(read, Task.Delay(200)) == read)
            {
                closed = true;
                try
                {
                    var n = await read;
                    if (n > 0) Assert.StartsWith("HTTP/1.1 408", Encoding.ASCII.GetString(buffer, 0, n), StringComparison.Ordinal);
                }
                catch (IOException)
                {
                }
                break;
            }
            try
            {
                await tls.WriteAsync(" "u8.ToArray());
                await tls.FlushAsync();
            }
            catch (IOException)
            {
                closed = true;
                break;
            }
        }
        Assert.True(closed, "the hub must give up on a body that takes too long, however steadily it trickles");
        Assert.True(watch.Elapsed < TimeSpan.FromSeconds(5), $"took {watch.Elapsed}");
    }
}
