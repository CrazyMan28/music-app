using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;
using Microsoft.UI.Xaml.Media;
using Microsoft.UI.Xaml.Media.Imaging;
using MusicApp.Core.Playback;
using MusicApp.Presentation;

namespace MusicApp.WinUI.Helpers;

/// <summary>Small functions used from {x:Bind} in XAML (compiled, so no reflection converters).</summary>
public static class Bind
{
    public static Visibility Visible(bool value) => value ? Visibility.Visible : Visibility.Collapsed;

    public static Visibility Collapsed(bool value) => value ? Visibility.Collapsed : Visibility.Visible;

    public static bool Not(bool value) => !value;

    /// <summary>Shown only when there is a notice and it hasn't been dismissed.</summary>
    public static bool IsOpen(Notice? notice, bool open) => notice is not null && open;

    public static string Text(string? value) => value ?? "";

    public static InfoBarSeverity Severity(Notice? notice) => notice?.Severity switch
    {
        NoticeSeverity.Success => InfoBarSeverity.Success,
        NoticeSeverity.Warning => InfoBarSeverity.Warning,
        NoticeSeverity.Error => InfoBarSeverity.Error,
        _ => InfoBarSeverity.Informational,
    };

    public static string NoticeTitle(Notice? notice) => notice?.Title ?? "";

    public static string NoticeMessage(Notice? notice) => notice?.Message ?? "";

    /// <summary>A web or file image, or nothing (Image shows its placeholder background).</summary>
    public static ImageSource? Image(string? url)
    {
        if (!Uri.TryCreate(url, UriKind.Absolute, out var uri)) return null;
        // Decode at the size it is shown, not the full 480x360 YouTube thumbnail.
        return new BitmapImage(uri) { DecodePixelWidth = 96, DecodePixelType = DecodePixelType.Logical };
    }

    public static string HeartGlyph(bool liked) => liked ? Glyphs.HeartFilled : Glyphs.Heart;

    public static string LikeLabel(bool liked) => liked ? "Unlike" : "Like";

    public static string PlayPauseGlyph(bool playing) => playing ? Glyphs.Pause : Glyphs.Play;

    public static string RepeatGlyph(RepeatMode mode) => mode == RepeatMode.One ? Glyphs.RepeatOne : Glyphs.RepeatAll;

    public static bool? IsRepeatOn(RepeatMode mode) => mode != RepeatMode.Off;

    public static bool? Checked(bool value) => value;

    public static string VolumeGlyph(double volume) => volume switch
    {
        <= 0 => Glyphs.Mute,
        < 34 => Glyphs.Volume1,
        < 67 => Glyphs.Volume2,
        _ => Glyphs.Volume3,
    };

    /// <summary>The seek slider's maximum; never 0, or the thumb jumps to the end before a song loads.</summary>
    public static double SliderMax(double duration) => duration > 0 ? duration : 1;

    public static int Badge(int count) => count;
}

/// <summary>Segoe Fluent Icons (Windows 11) / Segoe MDL2 Assets (Windows 10) code points.</summary>
public static class Glyphs
{
    public const string Play = "\uE768";
    public const string Pause = "\uE769";
    public const string Previous = "\uE892";
    public const string Next = "\uE893";
    public const string Shuffle = "\uE8B1";
    public const string RepeatAll = "\uE8EE";
    public const string RepeatOne = "\uE8ED";
    public const string Heart = "\uEB51";
    public const string HeartFilled = "\uEB52";
    public const string Mute = "\uE74F";
    public const string Volume1 = "\uE993";
    public const string Volume2 = "\uE994";
    public const string Volume3 = "\uE995";
    public const string Download = "\uE896";
    public const string Delete = "\uE74D";
    public const string Folder = "\uE838";
    public const string Add = "\uE710";
    public const string Rename = "\uE8AC";
    public const string List = "\uE8FD";
    public const string MusicNote = "\uE8D6";
    public const string Queue = "\uE90B";
    public const string PlayNext = "\uE7B2";
}
