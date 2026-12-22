using MusicApp.Core.Library;

namespace MusicApp.Linux.Ui;

/// <summary>A song in a GTK list model (Gio.ListStore holds GObjects).</summary>
[GObject.Subclass<GObject.Object>]
public partial class SongObject
{
    public Song Song { get; private set; } = null!;
    public bool Liked { get; private set; }

    public static SongObject Create(Song song, bool liked)
    {
        var o = NewWithProperties([]);
        o.Song = song;
        o.Liked = liked;
        return o;
    }
}
