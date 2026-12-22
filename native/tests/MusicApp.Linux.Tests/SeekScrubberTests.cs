using Microsoft.Extensions.Time.Testing;
using MusicApp.Linux.Ui;

namespace MusicApp.Linux.Tests;

public sealed class SeekScrubberTests
{
    private readonly FakeTimeProvider _clock = new();
    private readonly List<TimeSpan> _seeks = [];
    private readonly SeekScrubber _scrubber;

    public SeekScrubberTests() => _scrubber = new SeekScrubber(t => { lock (_seeks) _seeks.Add(t); }, _clock);

    [Fact]
    public void Dragging_the_slider_seeks_once_where_it_stops()
    {
        for (var s = 10; s <= 60; s += 5)
        {
            _scrubber.Moved(s); // one change-value per pointer motion
            _clock.Advance(TimeSpan.FromMilliseconds(30));
        }
        Assert.Empty(_seeks); // no accurate flushing seek per motion
        Assert.True(_scrubber.IsScrubbing); // the position ticker leaves the slider alone

        _clock.Advance(SeekScrubber.QuietTime);

        Assert.Equal([TimeSpan.FromSeconds(60)], _seeks);
        Assert.False(_scrubber.IsScrubbing);
    }

    [Fact]
    public void A_negative_value_seeks_to_the_start()
    {
        _scrubber.Moved(-3);
        _clock.Advance(SeekScrubber.QuietTime);
        Assert.Equal([TimeSpan.Zero], _seeks);
    }
}
