using Microsoft.Extensions.Time.Testing;
using MusicApp.Core.Library;
using MusicApp.Core.Playback;
using MusicApp.Core.Presence;
using MusicApp.Core.Settings;
using MusicApp.Core.Tests.Fakes;

namespace MusicApp.Core.Tests.Presence;

/// <summary>
/// Ported from shared/src/desktopTest/.../presence/DiscordPresenceControllerTest.kt. On the PC there is no
/// account link: sharing follows the ShareOnDiscord setting alone.
/// </summary>
public sealed class PresenceControllerTests : IAsyncDisposable
{
    private readonly FakeTimeProvider _clock = new(DateTimeOffset.FromUnixTimeMilliseconds(1_000_000));
    private readonly FakePlayer _player = new();
    private readonly FakeSettingsStore _settings;
    private readonly FakeDiscordPresence _discord = new();
    private PresenceController? _controller;

    public PresenceControllerTests() => _settings = new FakeSettingsStore(new AppSettings { ShareOnDiscord = true });

    public async ValueTask DisposeAsync()
    {
        if (_controller is not null) await _controller.DisposeAsync();
    }

    private PresenceController Start(bool share = true)
    {
        if (!share) _settings.Update(s => s with { ShareOnDiscord = false });
        _controller = new PresenceController(_player, _settings, _discord, _clock);
        _controller.Start();
        return _controller;
    }

    /// <summary>Runs queued work and lets any rate-limit wait pass (like advanceUntilIdle).</summary>
    private async Task Settle()
    {
        for (var i = 0; i < 5; i++)
        {
            await _controller!.WhenIdleAsync().WaitAsync(TimeSpan.FromSeconds(10));
            _clock.Advance(TimeSpan.FromSeconds(1));
        }
        await _controller!.WhenIdleAsync().WaitAsync(TimeSpan.FromSeconds(10));
    }

    private static readonly Song One = new(1, "Song One", "Artist", "v1", "/m/v1.m4a", 180_000, DateTimeOffset.UnixEpoch, null);
    private static readonly Song Two = new(2, "Song Two", "Artist", "v2", "/m/v2.m4a", 180_000, DateTimeOffset.UnixEpoch, null);

    private static NowPlaying At(Song song, int positionSec, bool playing = true) =>
        new(song, playing, TimeSpan.FromSeconds(positionSec), TimeSpan.FromMinutes(3));

    [Fact]
    public async Task FollowsPlayPauseSeekTrackChangeAndStop()
    {
        Start();
        await Settle();
        _player.Current = At(One, 0);
        await Settle();
        var startedAt = _clock.GetUtcNow();
        _clock.Advance(TimeSpan.FromSeconds(5));
        _player.Current = At(One, 10); // normal progress (the Settle above let 5 s pass too): nothing new
        await Settle();
        _player.Current = At(One, 15, playing: false);
        await Settle();
        _player.Current = At(One, 90); // resumed after seeking
        var resumedAt = _clock.GetUtcNow();
        await Settle();
        _player.Current = At(Two, 0);
        await Settle();
        _player.Current = null; // stop
        await Settle();

        Assert.Equal(
            ["connect", "clear", "set:Song One:playing", "set:Song One:paused", "set:Song One:playing", "set:Song Two:playing", "clear"],
            _discord.Log);
        Assert.Equal(resumedAt.AddSeconds(-90), _discord.Shown[2].StartedAt);
        Assert.NotEqual(startedAt, resumedAt);
    }

    [Fact]
    public async Task ARestoredPausedSessionIsNotShownUntilTheFirstPlay()
    {
        _player.Current = At(One, 42, playing: false); // resumed paused at launch
        Start();
        await Settle();
        _player.Current = At(One, 50, playing: false); // a seek while paused
        await Settle();
        Assert.Empty(_discord.Shown);

        _player.Current = At(One, 50); // the user presses play
        await Settle();
        _player.Current = At(One, 60, playing: false); // from now on, paused is shown as paused
        await Settle();
        Assert.Equal(["connect", "clear", "set:Song One:playing", "set:Song One:paused"], _discord.Log);
    }

    [Fact]
    public async Task ASongStartedAtLaunchIsShownAtOnce()
    {
        _player.Current = At(One, 0);
        Start();
        await Settle();
        Assert.Equal("set:Song One:playing", _discord.Log[^1]);
    }

    [Fact]
    public async Task SendsNothingWhileTheSwitchIsOff()
    {
        Start(share: false);
        _player.Current = At(One, 0);
        await Settle();
        Assert.Empty(_discord.Shown);
        Assert.DoesNotContain("connect", _discord.Log);
    }

    [Fact]
    public async Task TurningTheSwitchOffClearsAndDisconnects()
    {
        Start();
        _player.Current = At(One, 0);
        await Settle();
        _settings.Update(s => s with { ShareOnDiscord = false });
        await Settle();
        Assert.Equal(["clear", "disconnect"], _discord.Log.SkipWhile(e => e != "set:Song One:playing").Skip(1));
        _player.Current = At(Two, 0);
        await Settle();
        Assert.DoesNotContain(_discord.Shown, a => a.Title == "Song Two");
    }

    [Fact]
    public async Task TurningTheSwitchOnConnectsAndShowsTheCurrentSong()
    {
        Start(share: false);
        _player.Current = At(One, 0);
        await Settle();
        _settings.Update(s => s with { ShareOnDiscord = true });
        await Settle();
        Assert.Equal(["connect", "set:Song One:playing"], _discord.Log);
    }

    [Fact]
    public async Task OtherSettingChangesDoNotReconnect()
    {
        Start();
        await Settle();
        _settings.Update(s => s with { Volume = 0.1 });
        await Settle();
        Assert.Single(_discord.Log, e => e == "connect");
    }

    [Fact]
    public async Task NeverMoreThanOneUpdateASecond()
    {
        Start();
        await _controller!.WhenIdleAsync(); // connect + the leftover clear, at this very moment
        _player.Current = At(One, 0);
        await _controller.WhenIdleAsync();
        _player.Current = At(One, 0, playing: false);
        await _controller.WhenIdleAsync();
        _player.Current = At(Two, 0);
        await _controller.WhenIdleAsync();
        Assert.Equal(["connect", "clear"], _discord.Log); // the leftover clear just used this second

        _clock.Advance(TimeSpan.FromMilliseconds(999));
        await _controller.WhenIdleAsync();
        Assert.Equal(2, _discord.Log.Count);
        _clock.Advance(TimeSpan.FromMilliseconds(1));
        await _controller.WhenIdleAsync();
        Assert.Equal(["connect", "clear", "set:Song Two:playing"], _discord.Log); // the changes in between were folded together
    }

    [Fact]
    public async Task AFreshConnectionResendsWhatIsPlaying()
    {
        Start();
        _player.Current = At(One, 0);
        await Settle();
        _discord.SetStatus(new DiscordStatus(DiscordState.Problem, Message: "Lost the connection"));
        await Settle();
        _discord.SetStatus(new DiscordStatus(DiscordState.Connected, "tester")); // Discord came back
        await Settle();
        Assert.Equal(2, _discord.Log.Count(e => e == "set:Song One:playing"));
    }

    [Fact]
    public async Task AnUpdateLostToAQuickReconnectIsSentAgain()
    {
        Start();
        await Settle();
        _discord.LoseNextActivity = true;
        _player.Current = At(One, 0);
        await Settle();

        Assert.Equal(["connect", "clear", "lost:Song One", "set:Song One:playing"], _discord.Log);
    }

    [Fact]
    public async Task AReconnectBetweenTwoUpdatesResendsTheSong()
    {
        Start();
        await Settle();
        _player.Current = At(One, 0);
        await _controller!.WhenIdleAsync().WaitAsync(TimeSpan.FromSeconds(10)); // sent; the next update must wait 1 s
        // Discord drops and is back inside that window: the next update never sees it disconnected.
        _discord.SetStatus(new DiscordStatus(DiscordState.Problem));
        _discord.SetStatus(new DiscordStatus(DiscordState.Connected, "tester"));
        await Settle();

        Assert.Equal(["connect", "clear", "set:Song One:playing", "set:Song One:playing"], _discord.Log);
    }

    [Fact]
    public async Task ADiscordThatStartsLaterGetsTheSongOnceConnected()
    {
        _discord.ConnectSucceeds = false;
        Start();
        _player.Current = At(One, 0);
        await Settle();
        Assert.Empty(_discord.Shown);
        _discord.SetStatus(new DiscordStatus(DiscordState.Connected, "tester"));
        await Settle();
        Assert.Equal("Song One", Assert.Single(_discord.Shown).Title);
    }

    [Fact]
    public async Task ABrokenDiscordNeverReachesThePlayer()
    {
        _discord.Failing = true;
        Start();
        _player.Current = At(One, 0);
        await Settle();
        _discord.SetStatus(new DiscordStatus(DiscordState.Connected, null)); // came up, then every call fails
        _player.Current = At(One, 0, playing: false);
        await Settle();
        Assert.False(_player.Current!.IsPlaying);
    }

    [Fact]
    public async Task DisposeStopsListening()
    {
        var c = Start();
        await Settle();
        await c.DisposeAsync();
        _controller = null;
        Assert.False(_player.HasListeners);
        Assert.False(_discord.HasListeners);
    }
}
