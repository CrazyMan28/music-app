using System.Text;
using QRCoder;

namespace MusicApp.Core.Sync;

/// <summary>A QR code as a square grid of modules; true is dark. There is no quiet zone in the grid.</summary>
public sealed class QrMatrix
{
    private readonly bool[] _modules;

    public QrMatrix(int size, bool[] modules)
    {
        if (modules.Length != size * size) throw new ArgumentException("Matrix data does not match its size", nameof(modules));
        Size = size;
        _modules = modules;
    }

    public int Size { get; }

    public bool this[int x, int y] => _modules[y * Size + x];

    /// <summary>Out-of-range reads are light, which is what the quiet zone around the code needs.</summary>
    public bool IsDark(int x, int y) => x >= 0 && x < Size && y >= 0 && y < Size && this[x, y];

    /// <summary>Half-block characters, two module rows per line, black on white (as the relay prints it).</summary>
    public string ToTerminalString(int quietZone = 2)
    {
        var lines = new List<string>();
        for (var y = -quietZone; y < Size + quietZone; y += 2)
        {
            var line = new StringBuilder("\u001B[47;30m");
            for (var x = -quietZone; x < Size + quietZone; x++)
            {
                var top = IsDark(x, y);
                var bottom = IsDark(x, y + 1);
                line.Append(top && bottom ? '█' : top ? '▀' : bottom ? '▄' : ' ');
            }
            lines.Add(line.Append("\u001B[0m").ToString());
        }
        return string.Join('\n', lines);
    }
}

/// <summary>
/// Encodes pairing links the way the Kotlin side does (zxing 3.5: error correction M, UTF-8 with an ECI
/// header, byte mode). QRCoder builds the code; the mask is then chosen again with zxing's penalty
/// rules (MaskUtil), so the picture is module-for-module what the old app and the relay show.
/// </summary>
public static class QrCode
{
    private const int QuietZone = 4; // QRCoder's module matrix includes one
    private const int FormatMask = 0x5412;
    private const int FormatPolynomial = 0x537;

    public static QrMatrix Encode(string text)
    {
        using var generator = new QRCodeGenerator();
        using var data = generator.CreateQrCode(text, QRCodeGenerator.ECCLevel.M, forceUtf8: true, utf8BOM: false, eciMode: QRCodeGenerator.EciMode.Utf8);
        var rows = data.ModuleMatrix;
        var size = rows.Count - 2 * QuietZone;
        var m = new bool[size, size]; // [x, y]
        for (var y = 0; y < size; y++)
            for (var x = 0; x < size; x++)
                m[x, y] = rows[y + QuietZone][x + QuietZone];

        var function = FunctionModules(size);
        var used = ReadMask(m, size);
        // Strip QRCoder's mask, then pick the mask zxing would.
        for (var y = 0; y < size; y++)
            for (var x = 0; x < size; x++)
                if (!function[x, y] && MaskBit(used, x, y)) m[x, y] = !m[x, y];

        bool[,]? best = null;
        var bestPenalty = int.MaxValue;
        for (var mask = 0; mask < 8; mask++)
        {
            var candidate = (bool[,])m.Clone();
            for (var y = 0; y < size; y++)
                for (var x = 0; x < size; x++)
                    if (!function[x, y] && MaskBit(mask, x, y)) candidate[x, y] = !candidate[x, y];
            WriteFormat(candidate, size, mask);
            var penalty = Penalty(candidate, size);
            if (penalty < bestPenalty)
            {
                bestPenalty = penalty;
                best = candidate;
            }
        }

        var modules = new bool[size * size];
        for (var y = 0; y < size; y++)
            for (var x = 0; x < size; x++)
                modules[y * size + x] = best![x, y];
        return new QrMatrix(size, modules);
    }

    // ---- structure ---------------------------------------------------------------------------------

    /// <summary>Finder patterns with separators and format areas, timing, alignment, version info.</summary>
    private static bool[,] FunctionModules(int size)
    {
        var f = new bool[size, size];
        void Fill(int x0, int y0, int w, int h)
        {
            for (var y = Math.Max(0, y0); y < Math.Min(size, y0 + h); y++)
                for (var x = Math.Max(0, x0); x < Math.Min(size, x0 + w); x++)
                    f[x, y] = true;
        }
        Fill(0, 0, 9, 9);
        Fill(size - 8, 0, 8, 9);
        Fill(0, size - 8, 9, 8);
        Fill(6, 0, 1, size);
        Fill(0, 6, size, 1);
        var version = (size - 17) / 4;
        var centers = AlignmentCenters(version, size);
        foreach (var cy in centers)
            foreach (var cx in centers)
            {
                var overlapsFinder = (cx == 6 && cy == 6) || (cx == 6 && cy == size - 7) || (cx == size - 7 && cy == 6);
                if (!overlapsFinder) Fill(cx - 2, cy - 2, 5, 5);
            }
        if (version >= 7)
        {
            Fill(size - 11, 0, 3, 6);
            Fill(0, size - 11, 6, 3);
        }
        return f;
    }

    private static List<int> AlignmentCenters(int version, int size)
    {
        if (version == 1) return [];
        var count = version / 7 + 2;
        var step = version == 32 ? 26 : (version * 4 + count * 2 + 1) / (count * 2 - 2) * 2;
        var result = new List<int>();
        for (int i = 0, pos = size - 7; i < count - 1; i++, pos -= step) result.Insert(0, pos);
        result.Insert(0, 6);
        return result;
    }

    // zxing MatrixUtil.TYPE_INFO_COORDINATES, as (x, y).
    private static readonly (int X, int Y)[] TypeInfo =
        [(8, 0), (8, 1), (8, 2), (8, 3), (8, 4), (8, 5), (8, 7), (8, 8), (7, 8), (5, 8), (4, 8), (3, 8), (2, 8), (1, 8), (0, 8)];

    private static int FormatBits(int mask)
    {
        var value = (0b00 << 3) | mask; // error correction M is 00
        var bch = value << 10;
        for (var bit = 14; bit >= 10; bit--)
            if ((bch & (1 << bit)) != 0) bch ^= FormatPolynomial << (bit - 10);
        return ((value << 10) | bch) ^ FormatMask;
    }

    private static void WriteFormat(bool[,] m, int size, int mask)
    {
        var bits = FormatBits(mask);
        for (var i = 0; i < 15; i++)
        {
            var bit = ((bits >> i) & 1) == 1;
            var (x1, y1) = TypeInfo[i];
            m[x1, y1] = bit;
            if (i < 8) m[size - i - 1, 8] = bit;
            else m[8, size - 7 + (i - 8)] = bit;
        }
    }

    private static int ReadMask(bool[,] m, int size)
    {
        var bits = 0;
        for (var i = 0; i < 15; i++)
            if (m[TypeInfo[i].X, TypeInfo[i].Y]) bits |= 1 << i;
        for (var mask = 0; mask < 8; mask++)
            if (FormatBits(mask) == bits) return mask;
        throw new InvalidOperationException("Unexpected QR format information");
    }

    /// <summary>zxing MaskUtil.getDataMaskBit (x is the column, y the row).</summary>
    private static bool MaskBit(int mask, int x, int y) => mask switch
    {
        0 => (y + x) % 2 == 0,
        1 => y % 2 == 0,
        2 => x % 3 == 0,
        3 => (y + x) % 3 == 0,
        4 => (y / 2 + x / 3) % 2 == 0,
        5 => y * x % 2 + y * x % 3 == 0,
        6 => (y * x % 2 + y * x % 3) % 2 == 0,
        _ => (y * x % 3 + (y + x) % 2) % 2 == 0,
    };

    // ---- zxing MaskUtil penalties --------------------------------------------------------------------

    private static int Penalty(bool[,] m, int size) => Rule1(m, size, true) + Rule1(m, size, false) + Rule2(m, size) + Rule3(m, size) + Rule4(m, size);

    private static int Rule1(bool[,] m, int size, bool horizontal)
    {
        var penalty = 0;
        for (var i = 0; i < size; i++)
        {
            var run = 0;
            int previous = -1;
            for (var j = 0; j < size; j++)
            {
                var bit = (horizontal ? m[j, i] : m[i, j]) ? 1 : 0;
                if (bit == previous) run++;
                else
                {
                    if (run >= 5) penalty += 3 + (run - 5);
                    run = 1;
                    previous = bit;
                }
            }
            if (run >= 5) penalty += 3 + (run - 5);
        }
        return penalty;
    }

    private static int Rule2(bool[,] m, int size)
    {
        var penalty = 0;
        for (var y = 0; y < size - 1; y++)
            for (var x = 0; x < size - 1; x++)
            {
                var v = m[x, y];
                if (v == m[x + 1, y] && v == m[x, y + 1] && v == m[x + 1, y + 1]) penalty++;
            }
        return penalty * 3;
    }

    private static int Rule3(bool[,] m, int size)
    {
        var count = 0;
        bool H(int x, int y) => m[x, y];
        bool V(int x, int y) => m[x, y];
        bool WhiteH(int y, int from, int to)
        {
            if (from < 0 || size < to) return false;
            for (var i = from; i < to; i++) if (m[i, y]) return false;
            return true;
        }
        bool WhiteV(int x, int from, int to)
        {
            if (from < 0 || size < to) return false;
            for (var i = from; i < to; i++) if (m[x, i]) return false;
            return true;
        }
        for (var y = 0; y < size; y++)
            for (var x = 0; x < size; x++)
            {
                if (x + 6 < size && H(x, y) && !H(x + 1, y) && H(x + 2, y) && H(x + 3, y) && H(x + 4, y) && !H(x + 5, y) && H(x + 6, y) &&
                    (WhiteH(y, x - 4, x) || WhiteH(y, x + 7, x + 11))) count++;
                if (y + 6 < size && V(x, y) && !V(x, y + 1) && V(x, y + 2) && V(x, y + 3) && V(x, y + 4) && !V(x, y + 5) && V(x, y + 6) &&
                    (WhiteV(x, y - 4, y) || WhiteV(x, y + 7, y + 11))) count++;
            }
        return count * 40;
    }

    private static int Rule4(bool[,] m, int size)
    {
        var dark = 0;
        foreach (var v in m) if (v) dark++;
        var total = size * size;
        return Math.Abs(dark * 2 - total) * 10 / total * 10;
    }
}
