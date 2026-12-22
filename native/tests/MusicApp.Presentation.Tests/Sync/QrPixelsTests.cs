using MusicApp.Core.Sync;
using MusicApp.Presentation.Sync;

namespace MusicApp.Presentation.Tests.Sync;

public class QrPixelsTests
{
    private static (byte B, byte G, byte R, byte A) Pixel(QrBitmap bitmap, int x, int y)
    {
        var i = (y * bitmap.Size + x) * 4;
        return (bitmap.Bgra[i], bitmap.Bgra[i + 1], bitmap.Bgra[i + 2], bitmap.Bgra[i + 3]);
    }

    private static readonly (byte, byte, byte, byte) Black = (0, 0, 0, 255);
    private static readonly (byte, byte, byte, byte) White = (255, 255, 255, 255);

    [Fact]
    public void Modules_are_whole_black_squares_on_white_inside_a_white_quiet_zone()
    {
        var qr = new QrMatrix(2, [true, false, false, true]);
        var bitmap = QrPixels.Render(qr, modulePixels: 2, quietZone: 1);

        Assert.Equal(8, bitmap.Size);
        Assert.Equal(8 * 8 * 4, bitmap.Bgra.Length);
        // Quiet zone
        Assert.Equal(White, Pixel(bitmap, 0, 0));
        Assert.Equal(White, Pixel(bitmap, 1, 7));
        // Module (0,0) dark: pixels 2..3
        Assert.Equal(Black, Pixel(bitmap, 2, 2));
        Assert.Equal(Black, Pixel(bitmap, 3, 3));
        // Module (1,0) light, (0,1) light, (1,1) dark
        Assert.Equal(White, Pixel(bitmap, 4, 2));
        Assert.Equal(White, Pixel(bitmap, 2, 4));
        Assert.Equal(Black, Pixel(bitmap, 5, 5));
        Assert.Equal(White, Pixel(bitmap, 6, 6));
    }

    [Fact]
    public void The_default_quiet_zone_is_four_modules()
    {
        var qr = QrCode.Encode("musicapp://pair?x");
        var bitmap = QrPixels.Render(qr, modulePixels: 3);
        Assert.Equal((qr.Size + 8) * 3, bitmap.Size);
        Assert.Equal(White, Pixel(bitmap, 4 * 3 - 1, 4 * 3 - 1));
        // Every QR code starts with a finder pattern: its corner module is dark.
        Assert.Equal(Black, Pixel(bitmap, 4 * 3, 4 * 3));
    }

    [Theory]
    [InlineData(25, 320, 1.0, 9)]
    [InlineData(25, 320, 1.5, 14)]
    [InlineData(41, 320, 2.0, 13)]
    [InlineData(57, 10, 1.0, 1)]
    public void Module_size_is_a_whole_number_of_screen_pixels_fitting_the_space(int modules, double logical, double scale, int expected)
    {
        Assert.Equal(expected, QrPixels.ModulePixels(modules, logical, scale));
    }
}
