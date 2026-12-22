using Microsoft.UI.Xaml.Controls;
using MusicApp.Core.Library;
using MusicApp.Presentation;

namespace MusicApp.WinUI.Helpers;

/// <summary>The right-click menu of a song row (built when opened, so "Add to playlist" is current).</summary>
internal static class SongMenus
{
    public static MenuFlyout Build(
        SongItem item,
        IReadOnlyList<Playlist> playlists,
        Action play,
        Action playNext,
        Action addToQueue,
        Action<long> addToPlaylist,
        Action toggleLike,
        Action showInFolder,
        Action? delete,
        Action? removeFromPlaylist)
    {
        var menu = new MenuFlyout();
        menu.Items.Add(Item("Play", Glyphs.Play, play));
        menu.Items.Add(Item("Play next", Glyphs.PlayNext, playNext));
        menu.Items.Add(Item("Add to queue", Glyphs.Queue, addToQueue));

        var addTo = new MenuFlyoutSubItem { Text = "Add to playlist", Icon = new FontIcon { Glyph = Glyphs.Add } };
        if (playlists.Count == 0)
        {
            addTo.Items.Add(new MenuFlyoutItem { Text = "No playlists yet (create one in Playlists)", IsEnabled = false });
        }
        foreach (var playlist in playlists)
        {
            var id = playlist.Id;
            addTo.Items.Add(Item(playlist.Name, null, () => addToPlaylist(id)));
        }
        menu.Items.Add(addTo);

        menu.Items.Add(Item(item.IsLiked ? "Unlike" : "Like", item.IsLiked ? Glyphs.HeartFilled : Glyphs.Heart, toggleLike));
        menu.Items.Add(new MenuFlyoutSeparator());
        menu.Items.Add(Item("Show in folder", Glyphs.Folder, showInFolder));
        if (removeFromPlaylist is not null) menu.Items.Add(Item("Remove from this playlist", Glyphs.Delete, removeFromPlaylist));
        if (delete is not null) menu.Items.Add(Item("Delete from library…", Glyphs.Delete, delete));
        return menu;
    }

    private static MenuFlyoutItem Item(string text, string? glyph, Action action)
    {
        var item = new MenuFlyoutItem { Text = text };
        if (glyph is not null) item.Icon = new FontIcon { Glyph = glyph };
        item.Click += (_, _) => action();
        return item;
    }
}
