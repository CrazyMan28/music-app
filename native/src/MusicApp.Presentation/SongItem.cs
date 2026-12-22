using CommunityToolkit.Mvvm.ComponentModel;
using MusicApp.Core.Library;

namespace MusicApp.Presentation;

/// <summary>One row of a song list.</summary>
public sealed partial class SongItem(Song song, bool isLiked) : ObservableObject
{
    public Song Song { get; } = song;
    public long Id => Song.Id;
    public string Title => Song.Title;
    public string Artist => Song.Artist;
    public string DurationText => Format.Duration(Song.DurationMs);

    [ObservableProperty]
    public partial bool IsLiked { get; set; } = isLiked;
}
