using Microsoft.UI.Xaml.Data;
using MusicApp.Presentation;

namespace MusicApp.WinUI.Helpers;

/// <summary>Shows seconds as "3:05" in the seek slider's tooltip.</summary>
public sealed partial class TimeTextConverter : IValueConverter
{
    public object Convert(object value, Type targetType, object parameter, string language) =>
        value is double seconds ? Format.Duration(TimeSpan.FromSeconds(seconds)) : "";

    public object ConvertBack(object value, Type targetType, object parameter, string language) =>
        throw new NotSupportedException();
}
