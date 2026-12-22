using MusicApp.Core.Playback;

namespace MusicApp.Core.Tests.Playback;

/// <summary>The seek an engine can't do yet (Windows' MediaPlayer before MediaOpened) is held and done once it can.</summary>
public sealed class PendingSeekTests
{
    [Fact]
    public void ASeekThatCanBeDoneNowIsNotHeld()
    {
        var seek = new PendingSeek();
        Assert.True(seek.Request(TimeSpan.FromSeconds(5), canSeek: true));
        Assert.Equal(TimeSpan.FromSeconds(1), seek.Position(TimeSpan.FromSeconds(1)));
        Assert.Null(seek.TakeWhenSeekable(canSeek: true));
    }

    [Fact]
    public void ASeekBeforeTheFileIsOpenIsHeldReportedAndAppliedOnce()
    {
        var seek = new PendingSeek();
        Assert.False(seek.Request(TimeSpan.FromSeconds(90), canSeek: false));
        Assert.Equal(TimeSpan.FromSeconds(90), seek.Position(TimeSpan.Zero));
        Assert.Null(seek.TakeWhenSeekable(canSeek: false)); // a stale "opened" for the previous file
        Assert.Equal(TimeSpan.FromSeconds(90), seek.TakeWhenSeekable(canSeek: true));
        Assert.Null(seek.TakeWhenSeekable(canSeek: true));
        Assert.Equal(TimeSpan.FromSeconds(90), seek.Position(TimeSpan.FromSeconds(90)));
    }

    [Fact]
    public void OpeningAnotherFileDropsTheHeldSeek()
    {
        var seek = new PendingSeek();
        seek.Request(TimeSpan.FromSeconds(90), canSeek: false);
        seek.Reset();
        Assert.Equal(TimeSpan.Zero, seek.Position(TimeSpan.Zero));
        Assert.Null(seek.TakeWhenSeekable(canSeek: true));
    }

    [Fact]
    public void ALaterSeekReplacesTheHeldOneAndNegativeIsZero()
    {
        var seek = new PendingSeek();
        seek.Request(TimeSpan.FromSeconds(90), canSeek: false);
        seek.Request(TimeSpan.FromSeconds(-3), canSeek: false);
        Assert.Equal(TimeSpan.Zero, seek.TakeWhenSeekable(canSeek: true));
    }
}
