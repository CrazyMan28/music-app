using MusicApp.Core.Playback;
using MusicApp.Presentation.Shell;

namespace MusicApp.Presentation.Tests.Shell;

public class ShortcutListTests
{
    [Fact]
    public void Lists_every_action_once_with_all_its_keys()
    {
        var rows = ShortcutList.Rows(ShortcutMap.Default);

        Assert.Equal(Enum.GetValues<ShortcutAction>().Length, rows.Count);
        Assert.Equal(rows.Count, rows.Select(r => r.Action).Distinct().Count());
        var playPause = Assert.Single(rows, r => r.Action == ShortcutAction.PlayPause);
        Assert.Equal("Play or pause", playPause.Label);
        Assert.Equal("Space", playPause.Keys);
        var search = Assert.Single(rows, r => r.Action == ShortcutAction.Search);
        Assert.Equal("Ctrl+F or Ctrl+K", search.Keys);
        Assert.Equal("Ctrl+,", Assert.Single(rows, r => r.Action == ShortcutAction.Settings).Keys);
        Assert.Equal("Alt+Shift+B", Assert.Single(rows, r => r.Action == ShortcutAction.LikeCurrent).Keys);
    }

    [Fact]
    public void Rows_follow_the_order_of_the_actions()
    {
        var rows = ShortcutList.Rows(ShortcutMap.Default);
        Assert.Equal(Enum.GetValues<ShortcutAction>(), rows.Select(r => r.Action));
    }

    [Fact]
    public void Every_action_has_a_label()
    {
        foreach (var action in Enum.GetValues<ShortcutAction>())
        {
            Assert.False(string.IsNullOrWhiteSpace(ShortcutList.Label(action)));
            Assert.NotEqual(action.ToString(), ShortcutList.Label(action));
        }
    }

    [Fact]
    public void An_action_without_keys_is_left_out()
    {
        var map = new ShortcutMap([new ShortcutBinding(ShortcutAction.Next, new KeyChord(ShortcutKey.N, KeyModifiers.Ctrl))]);
        var row = Assert.Single(ShortcutList.Rows(map));
        Assert.Equal("Next song", row.Label);
        Assert.Equal("Ctrl+N", row.Keys);
    }
}
