using MusicApp.Core.Library;
using MusicApp.Core.Playback;
using MusicApp.Core.Presence;
using MusicApp.Core.Tests.Fakes;

namespace MusicApp.Core.Tests.Presence;

/// <summary>
/// The Discord "player" card: cover art, the elapsed bar, play/pause state in the small picture, and a
/// "Listen on YouTube Music" button, checked as the JSON the fake Discord receives.
/// </summary>
public sealed class DiscordPlayerTests : IAsyncDisposable
{
    private static readonly DateTimeOffset Now = DateTimeOffset.FromUnixTimeMilliseconds(1_700_000_000_000);
    private readonly FakeDiscordServer _discord = new();
    private readonly List<DiscordIpcPresence> _made = [];

    public async ValueTask DisposeAsync()
    {
        foreach (var p in _made) await p.DisposeAsync();
    }

    private async Task<DiscordIpcPresence> Connected(DiscordAssets? assets = null)
    {
        var p = new DiscordIpcPresence("1584451436337696870", _discord, 4242, TimeSpan.FromMilliseconds(50), TimeSpan.FromSeconds(5), assets);
        _made.Add(p);
        await p.ConnectAsync();
        var deadline = DateTime.UtcNow + TimeSpan.FromSeconds(10);
        while (p.Status.State != DiscordState.Connected && DateTime.UtcNow < deadline) await Task.Delay(10);
        return p;
    }

    private static NowPlaying Np(string videoId = "dQw4w9WgXcQ", string? art = "https://i.ytimg.com/vi/dQw4w9WgXcQ/hqdefault.jpg", bool playing = true) =>
        new(new Song(7, "Never Gonna Give You Up", "Rick Astley", videoId, "/music/x.m4a", 213_000, DateTimeOffset.UnixEpoch, art),
            playing, TimeSpan.FromSeconds(30), TimeSpan.FromSeconds(213));

    private async Task<System.Text.Json.Nodes.JsonObject> Sent(DiscordIpcPresence p, NowPlaying np)
    {
        await p.SetActivityAsync(PresenceMapper.Map(np, Now)!);
        return _discord.NextReceived()["args"]!["activity"]!.AsObject();
    }

    [Fact]
    public void TheMapperLinksTheSongOnYouTubeMusic()
    {
        Assert.Equal("https://music.youtube.com/watch?v=dQw4w9WgXcQ", PresenceMapper.Map(Np(), Now)!.ListenUrl);
        Assert.Equal("https://music.youtube.com/watch?v=dQw4w9WgXcQ", PresenceMapper.Map(Np(playing: false), Now)!.ListenUrl);
    }

    [Theory]
    [InlineData("")]
    [InlineData("  ")]
    [InlineData("a b")]
    [InlineData("x&list=evil")]
    [InlineData("short")] // an imported file's made-up id: YouTube ids are 11 characters
    [InlineData("dQw4w9WgXcQx")]
    public void AnIdThatIsNotAVideoIdGetsNoLink(string id) => Assert.Null(PresenceMapper.Map(Np(videoId: id), Now)!.ListenUrl);

    [Fact]
    public async Task TheButtonJsonMatchesTheKotlinDesktopTransport()
    {
        var a = await Sent(await Connected(), Np());
        Assert.Equal("""[{"label":"Listen on YouTube Music","url":"https://music.youtube.com/watch?v=dQw4w9WgXcQ"}]""", a["buttons"]!.ToJsonString());
    }

    [Fact]
    public async Task PlayingShowsCoverProgressStateAndTheButton()
    {
        var a = await Sent(await Connected(), Np());
        Assert.Equal(2, a["type"]!.GetValue<int>());
        Assert.Equal(2, a["status_display_type"]!.GetValue<int>());
        Assert.Equal("Never Gonna Give You Up", a["details"]!.GetValue<string>());
        Assert.Equal("by Rick Astley", a["state"]!.GetValue<string>());
        Assert.Equal(Now.AddSeconds(-30).ToUnixTimeMilliseconds(), a["timestamps"]!["start"]!.GetValue<long>());
        Assert.Equal(Now.AddSeconds(183).ToUnixTimeMilliseconds(), a["timestamps"]!["end"]!.GetValue<long>());
        var assets = a["assets"]!;
        Assert.Equal("https://i.ytimg.com/vi/dQw4w9WgXcQ/hqdefault.jpg", assets["large_image"]!.GetValue<string>());
        Assert.Equal("Never Gonna Give You Up", assets["large_text"]!.GetValue<string>());
        Assert.Equal("musicapp_logo", assets["small_image"]!.GetValue<string>());
        Assert.Equal("Playing on MusicApp", assets["small_text"]!.GetValue<string>());
        var button = Assert.Single(a["buttons"]!.AsArray())!;
        Assert.Equal("Listen on YouTube Music", button["label"]!.GetValue<string>());
        Assert.Equal("https://music.youtube.com/watch?v=dQw4w9WgXcQ", button["url"]!.GetValue<string>());
    }

    [Fact]
    public async Task PausedKeepsTheCardWithoutAClockAndSaysPaused()
    {
        var a = await Sent(await Connected(), Np(playing: false));
        Assert.Null(a["timestamps"]);
        Assert.Equal("Paused · Rick Astley", a["state"]!.GetValue<string>());
        Assert.Equal("Paused", a["assets"]!["small_text"]!.GetValue<string>());
        Assert.NotNull(a["buttons"]);
    }

    [Fact]
    public async Task WithoutCoverTheLogoIsTheBigPicture()
    {
        var a = await Sent(await Connected(), Np(art: null));
        Assert.Equal("musicapp_logo", a["assets"]!["large_image"]!.GetValue<string>());
        Assert.Null(a["assets"]!["small_image"]);
    }

    [Fact]
    public async Task UploadedPlayAndPauseIconsShowTheState()
    {
        var p = await Connected(new DiscordAssets { Playing = "state_playing", Paused = "state_paused" });
        Assert.Equal("state_playing", (await Sent(p, Np()))["assets"]!["small_image"]!.GetValue<string>());
        Assert.Equal("state_paused", (await Sent(p, Np(playing: false)))["assets"]!["small_image"]!.GetValue<string>());
        var noCover = await Sent(p, Np(art: null, playing: false));
        Assert.Equal("musicapp_logo", noCover["assets"]!["large_image"]!.GetValue<string>());
        Assert.Equal("state_paused", noCover["assets"]!["small_image"]!.GetValue<string>());
    }

    [Fact]
    public async Task NoLinkNoButtons()
    {
        var a = await Sent(await Connected(), Np(videoId: ""));
        Assert.Null(a["buttons"]);
    }

    [Fact]
    public async Task ALinkPastDiscordsLimitIsNotSent()
    {
        var p = await Connected();
        var activity = PresenceMapper.Map(Np(), Now)! with { ListenUrl = "https://music.youtube.com/watch?v=" + new string('a', 600) };
        await p.SetActivityAsync(activity);
        Assert.Null(_discord.NextReceived()["args"]!["activity"]!["buttons"]);
    }

    [Fact]
    public void ANewLinkIsANewCard()
    {
        var decider = new PresenceDecider();
        var a = PresenceMapper.Map(Np(), Now)!;
        decider.Applied(decider.Next(a));
        Assert.IsType<PresenceAction.Show>(decider.Next(a with { ListenUrl = null }));
    }
}
