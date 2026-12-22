using MusicApp.Core.Sync;

namespace MusicApp.Presentation.Sync;

/// <summary>A QR code as a square of 32-bit BGRA pixels (the layout of a WriteableBitmap), black on white.</summary>
public sealed record QrBitmap(int Size, byte[] Bgra);

/// <summary>
/// Draws a pairing code for a screen: every module a whole number of screen pixels, so it stays sharp at any
/// display scale, inside a white quiet zone. Always black on white, also in the dark theme: phone scanners
/// expect dark modules on a light background.
/// </summary>
public static class QrPixels
{
    /// <summary>The quiet zone the QR standard asks for, in modules.</summary>
    public const int QuietZone = 4;

    /// <summary>Screen pixels per module so the code and its quiet zone fit in <paramref name="logicalSize"/> at this display scale.</summary>
    public static int ModulePixels(int modules, double logicalSize, double rasterizationScale, int quietZone = QuietZone) =>
        Math.Max(1, (int)Math.Floor(logicalSize * rasterizationScale / (modules + 2 * quietZone)));

    public static QrBitmap Render(QrMatrix qr, int modulePixels, int quietZone = QuietZone)
    {
        ArgumentOutOfRangeException.ThrowIfLessThan(modulePixels, 1);
        ArgumentOutOfRangeException.ThrowIfNegative(quietZone);
        var size = (qr.Size + 2 * quietZone) * modulePixels;
        var pixels = new byte[size * size * 4];
        Array.Fill(pixels, (byte)255);
        for (var my = 0; my < qr.Size; my++)
        {
            for (var mx = 0; mx < qr.Size; mx++)
            {
                if (!qr[mx, my]) continue;
                var left = (mx + quietZone) * modulePixels;
                var top = (my + quietZone) * modulePixels;
                for (var y = top; y < top + modulePixels; y++)
                {
                    var row = (y * size + left) * 4;
                    for (var i = 0; i < modulePixels; i++)
                    {
                        // B, G, R to 0; alpha stays 255 (opaque black).
                        pixels[row + i * 4] = 0;
                        pixels[row + i * 4 + 1] = 0;
                        pixels[row + i * 4 + 2] = 0;
                    }
                }
            }
        }
        return new QrBitmap(size, pixels);
    }
}
