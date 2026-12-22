using System.Net;
using MusicApp.Linux.Ui;

namespace MusicApp.Linux.Tests;

public sealed class ArtworkCacheTests : IDisposable
{
    private readonly string _dir = Directory.CreateTempSubdirectory("musicapp-art-").FullName;

    public void Dispose() => Directory.Delete(_dir, recursive: true);

    private sealed class FakeHandler(Func<HttpRequestMessage, HttpResponseMessage> respond) : HttpMessageHandler
    {
        public int Calls;
        protected override async Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken ct)
        {
            Interlocked.Increment(ref Calls);
            await Task.Delay(50, ct);
            return respond(request);
        }
    }

    private static HttpResponseMessage Jpeg() => new(HttpStatusCode.OK) { Content = new ByteArrayContent([0xFF, 0xD8, 0xFF, 0xE0, 1, 2, 3]) };

    private static HttpResponseMessage WebP() => new(HttpStatusCode.OK)
    {
        Content = new ByteArrayContent([.. "RIFF"u8, 0, 0, 0, 0, .. "WEBPVP8 "u8, 1, 2]),
    };

    [Fact]
    public async Task A_youtube_webp_thumbnail_is_swapped_for_the_jpeg_one()
    {
        // GTK 4 reads WebP only with an extra gdk-pixbuf loader, and some MPRIS hosts not at all.
        var asked = new List<string>();
        var handler = new FakeHandler(r =>
        {
            lock (asked) asked.Add(r.RequestUri!.ToString());
            return r.RequestUri!.AbsolutePath.EndsWith("/hqdefault.jpg") ? Jpeg() : WebP();
        });
        var cache = new ArtworkCache(_dir, new HttpClient(handler));
        const string url = "https://i.ytimg.com/vi/djV11Xbc914/hq720.jpg?sqp=-oaymwEc&rs=AOn4";

        var file = await cache.GetAsync(url);

        Assert.NotNull(file);
        Assert.Equal(0xFF, File.ReadAllBytes(file)[0]);
        Assert.Equal(["https://i.ytimg.com/vi/djV11Xbc914/hq720.jpg?sqp=-oaymwEc&rs=AOn4", "https://i.ytimg.com/vi/djV11Xbc914/hqdefault.jpg"], asked);
        Assert.Equal(file, cache.Cached(url));
    }

    [Fact]
    public void Only_youtube_thumbnails_have_a_jpeg_fallback()
    {
        Assert.Equal("https://i.ytimg.com/vi/abc_-1/hqdefault.jpg", ArtworkCache.JpegFallback("https://i.ytimg.com/vi/abc_-1/hq720.jpg?sqp=x"));
        Assert.Equal("https://i.ytimg.com/vi/abc/hqdefault.jpg", ArtworkCache.JpegFallback("https://i.ytimg.com/vi_webp/abc/maxresdefault.webp"));
        Assert.Null(ArtworkCache.JpegFallback("https://i.ytimg.com/vi/abc/hqdefault.jpg"));
        Assert.Null(ArtworkCache.JpegFallback("https://example.com/vi/abc/x.webp"));
    }

    [Fact]
    public async Task Other_webp_covers_are_kept()
    {
        var cache = new ArtworkCache(_dir, new HttpClient(new FakeHandler(_ => WebP())));
        Assert.NotNull(await cache.GetAsync("https://example.com/cover.webp"));
    }

    [Fact]
    public async Task Downloads_once_and_then_serves_the_file()
    {
        var handler = new FakeHandler(_ => Jpeg());
        var cache = new ArtworkCache(_dir, new HttpClient(handler));
        const string url = "https://i.ytimg.com/vi/abc/hqdefault.jpg";

        Assert.Null(cache.Cached(url));
        var file = await cache.GetAsync(url);

        Assert.NotNull(file);
        Assert.True(File.Exists(file));
        Assert.Equal(file, cache.Cached(url));
        Assert.Equal(file, await cache.GetAsync(url));
        Assert.Equal(1, handler.Calls);
    }

    [Fact]
    public async Task Requests_at_the_same_time_share_one_download()
    {
        var handler = new FakeHandler(_ => Jpeg());
        var cache = new ArtworkCache(_dir, new HttpClient(handler));
        var files = await Task.WhenAll(Enumerable.Range(0, 5).Select(_ => cache.GetAsync("https://x/a.jpg")));
        Assert.Single(files.Distinct());
        Assert.Equal(1, handler.Calls);
    }

    [Fact]
    public async Task A_failed_download_is_null_and_leaves_no_file()
    {
        var cache = new ArtworkCache(_dir, new HttpClient(new FakeHandler(_ => new HttpResponseMessage(HttpStatusCode.NotFound))));
        Assert.Null(await cache.GetAsync("https://x/missing.jpg"));
        Assert.Empty(Directory.GetFiles(_dir));
    }

    [Fact]
    public async Task Only_web_and_local_images()
    {
        var handler = new FakeHandler(_ => Jpeg());
        var cache = new ArtworkCache(_dir, new HttpClient(handler));
        Assert.Null(await cache.GetAsync("ftp://x/a.jpg"));
        var local = Path.Combine(_dir, "local.jpg");
        File.WriteAllBytes(local, [1]);
        Assert.Equal(local, await cache.GetAsync(new Uri(local).AbsoluteUri));
        Assert.Equal(0, handler.Calls);
    }

    [Fact]
    public async Task Something_that_is_not_an_image_is_not_kept()
    {
        var cache = new ArtworkCache(_dir, new HttpClient(new FakeHandler(_ =>
            new HttpResponseMessage(HttpStatusCode.OK) { Content = new StringContent("<html>captive portal</html>") })));
        Assert.Null(await cache.GetAsync("https://x/a.jpg"));
    }
}
