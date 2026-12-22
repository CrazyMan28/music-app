using MusicApp.Presentation.Shell;

namespace MusicApp.Presentation.Tests.Shell;

public class LruCacheTests
{
    [Fact]
    public void Creates_once_per_key()
    {
        var cache = new LruCache<string, object>(4);
        var created = 0;
        var a = cache.GetOrAdd("a", _ => { created++; return new object(); });
        var again = cache.GetOrAdd("a", _ => { created++; return new object(); });
        Assert.Same(a, again);
        Assert.Equal(1, created);
    }

    [Fact]
    public void Drops_the_least_recently_used()
    {
        var cache = new LruCache<string, string>(2);
        cache.GetOrAdd("a", k => k);
        cache.GetOrAdd("b", k => k);
        cache.GetOrAdd("a", k => k); // a is fresh again
        cache.GetOrAdd("c", k => k); // drops b

        Assert.Equal(2, cache.Count);
        Assert.True(cache.Contains("a"));
        Assert.False(cache.Contains("b"));
        Assert.True(cache.Contains("c"));
    }

    [Fact]
    public void Needs_room_for_one()
    {
        Assert.Throws<ArgumentOutOfRangeException>(() => new LruCache<int, int>(0));
    }
}
