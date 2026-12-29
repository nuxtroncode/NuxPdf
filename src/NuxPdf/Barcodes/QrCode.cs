using System.Text;

namespace NuxPdf.Barcodes;

/// <summary>The dark and light squares of a QR code, made from a text by the rules of ISO/IEC 18004. It does not change once it is made.</summary>
internal sealed class QrCode
{
    /// <summary>The light border that a reader needs around the code, in squares (6.3.8).</summary>
    public const int QuietZone = 4;

    // For versions 1 to 40 and the levels L, M, Q and H (Table 9): the bytes of error correction in a block, and the number of blocks.
    private static readonly byte[][] CorrectionBytes =
    [
        [7, 10, 15, 20, 26, 18, 20, 24, 30, 18, 20, 24, 26, 30, 22, 24, 28, 30, 28, 28, 28, 28, 30, 30, 26, 28, 30, 30, 30, 30, 30, 30, 30, 30, 30, 30, 30, 30, 30, 30],
        [10, 16, 26, 18, 24, 16, 18, 22, 22, 26, 30, 22, 22, 24, 24, 28, 28, 26, 26, 26, 26, 28, 28, 28, 28, 28, 28, 28, 28, 28, 28, 28, 28, 28, 28, 28, 28, 28, 28, 28],
        [13, 22, 18, 26, 18, 24, 18, 22, 20, 24, 28, 26, 24, 20, 30, 24, 28, 28, 26, 30, 28, 30, 30, 30, 30, 28, 30, 30, 30, 30, 30, 30, 30, 30, 30, 30, 30, 30, 30, 30],
        [17, 28, 22, 16, 22, 28, 26, 26, 24, 28, 24, 28, 22, 24, 24, 30, 28, 28, 26, 28, 30, 24, 30, 30, 30, 30, 30, 30, 30, 30, 30, 30, 30, 30, 30, 30, 30, 30, 30, 30],
    ];
    private static readonly byte[][] Blocks =
    [
        [1, 1, 1, 1, 1, 2, 2, 2, 2, 4, 4, 4, 4, 4, 6, 6, 6, 6, 7, 8, 8, 9, 9, 10, 12, 12, 12, 13, 14, 15, 16, 17, 18, 19, 19, 20, 21, 22, 24, 25],
        [1, 1, 1, 2, 2, 4, 4, 4, 5, 5, 5, 8, 9, 9, 10, 10, 11, 13, 14, 16, 17, 17, 18, 20, 21, 23, 25, 26, 28, 29, 31, 33, 35, 37, 38, 40, 43, 45, 47, 49],
        [1, 1, 2, 2, 4, 4, 6, 6, 8, 8, 8, 10, 12, 16, 12, 17, 16, 18, 21, 20, 23, 23, 25, 27, 29, 34, 34, 35, 38, 40, 43, 45, 48, 51, 53, 56, 59, 62, 65, 68],
        [1, 1, 2, 4, 4, 4, 5, 6, 8, 8, 11, 11, 16, 16, 18, 16, 19, 21, 25, 25, 25, 34, 30, 32, 35, 37, 40, 42, 45, 48, 51, 54, 57, 60, 63, 66, 70, 74, 77, 81],
    ];

    public string Text { get; }
    /// <summary>1 to 40, by how much the code holds.</summary>
    public int Version { get; }
    /// <summary>How many squares the code has across and down, without its border.</summary>
    public int Size { get; }
    private readonly bool[] _dark;
    // The squares that are the same whatever the code holds, or that say how it is written. Empty once the code is made.
    private bool[] _fixed;

    /// <summary>Whether a square is dark, counted from the top left corner of the code without its border.</summary>
    public bool this[int x, int y] => _dark[y * Size + x];

    /// <summary>The same for a place that may be in the border, which is light.</summary>
    public bool IsDark(int x, int y) => (uint)x < (uint)Size && (uint)y < (uint)Size && this[x, y];

    /// <exception cref="ArgumentNullException">The text is null.</exception>
    /// <exception cref="ArgumentOutOfRangeException">The level is not one of the values there are.</exception>
    /// <exception cref="ArgumentException">The text is empty, too long, or has half a character.</exception>
    public QrCode(string text, QrErrorCorrection level, string textParameter, string levelParameter, bool gs1 = false)
    {
        ArgumentNullException.ThrowIfNull(text, textParameter);
        GivenNumber.OneOf(level, "The error correction of a QR code", levelParameter);
        Text = text;
        (byte[] data, Version) = QrText.Encode(gs1 ? Gs1Text.Read(text, textParameter) : text, level, textParameter, gs1);
        Size = 17 + 4 * Version;
        _dark = new bool[Size * Size];
        _fixed = new bool[Size * Size];
        SetFixed();
        SetFormat(level, 0);   // which squares it takes; what it says is known when the pattern is
        SetData(WithCorrection(data, Version, level));
        int mask = BestMask(level);
        Turn(mask);
        SetFormat(level, mask);
        _fixed = [];
    }

    private int BestMask(QrErrorCorrection level)
    {
        int best = 0, least = int.MaxValue;
        for (int mask = 0; mask < 8; mask++)
        {
            Turn(mask);
            SetFormat(level, mask);
            int points = Penalty();
            if (points < least) (best, least) = (mask, points);
            Turn(mask);   // a second time takes it off again
        }
        return best;
    }

    // ---- how much a code holds ---------------------------------------------------------------

    /// <summary>The bytes that a version has for data and error correction together: all its squares that are not fixed.</summary>
    private static int AllBytes(int version)
    {
        int size = 17 + 4 * version;
        // Without three finders with their borders, two lines of alternating squares, and 31 squares for the format.
        int squares = size * size - 3 * 64 - 2 * (size - 16) - 31;
        if (version > 1)
        {
            // Without the alignment patterns. Those at the top and at the left lie over five squares each of a line that is counted already.
            int across = version / 7 + 2;
            squares -= 25 * (across * across - 3) - 10 * (across - 2);
        }
        if (version >= 7) squares -= 36;   // the version, twice
        return squares / 8;
    }

    /// <summary>The bytes that a version has for data at a level (Table 7).</summary>
    internal static int DataBytes(int version, QrErrorCorrection level) =>
        AllBytes(version) - CorrectionBytes[(int)level][version - 1] * Blocks[(int)level][version - 1];

    // ---- error correction --------------------------------------------------------------------

    // The powers of 2 in the field of 256 numbers that the standard uses, twice over, and which power each number is.
    private static readonly byte[] Power = new byte[510], PowerOf = new byte[256];

    static QrCode()
    {
        for (int i = 0, x = 1; i < 255; i++)
        {
            Power[i] = Power[i + 255] = (byte)x;
            PowerOf[x] = (byte)i;
            x <<= 1;
            if (x > 255) x ^= 0x11D;
        }
    }

    /// <summary>
    /// Divides the data into blocks, works out the error correction of each (Reed-Solomon, 6.5), and takes a byte of each block in
    /// turn (6.6), so that a stain on the code damages a little of every block.
    /// </summary>
    internal static byte[] WithCorrection(byte[] data, int version, QrErrorCorrection level)
    {
        int count = CorrectionBytes[(int)level][version - 1], blocks = Blocks[(int)level][version - 1];
        // Some versions have blocks of two lengths: the longer ones, by one byte, come last.
        int length = data.Length / blocks, shorter = blocks - data.Length % blocks;
        // The product of (x - 2^i) for each byte of the correction, the highest power first.
        var divisor = new byte[count + 1];
        divisor[0] = 1;
        for (int i = 0; i < count; i++)
            for (int j = i + 1; j > 0; j--)
                if (divisor[j - 1] != 0) divisor[j] ^= Power[PowerOf[divisor[j - 1]] + i];

        var all = new byte[AllBytes(version)];
        var rest = new byte[count];
        for (int block = 0, at = 0; block < blocks; block++)
        {
            Array.Clear(rest);
            int own = block < shorter ? length : length + 1;
            for (int i = 0; i < own; i++)
            {
                byte value = data[at++];
                all[i < length ? i * blocks + block : length * blocks + block - shorter] = value;
                int factor = value ^ rest[0];
                Array.Copy(rest, 1, rest, 0, count - 1);
                rest[^1] = 0;
                if (factor == 0) continue;
                for (int j = 0; j < count; j++) rest[j] ^= Power[PowerOf[factor] + PowerOf[divisor[j + 1]]];
            }
            for (int i = 0; i < count; i++) all[data.Length + i * blocks + block] = rest[i];
        }
        return all;
    }

    // ---- the squares -------------------------------------------------------------------------

    private void Set(int x, int y, bool dark)
    {
        if ((uint)x >= (uint)Size || (uint)y >= (uint)Size) return;   // the border of a finder is partly outside
        _dark[y * Size + x] = dark;
        _fixed[y * Size + x] = true;
    }

    private void SetFixed()
    {
        for (int i = 0; i < Size; i++) { Set(6, i, i % 2 == 0); Set(i, 6, i % 2 == 0); }
        SetRings(3, 3, 4); SetRings(Size - 4, 3, 4); SetRings(3, Size - 4, 4);
        if (Version > 1)
        {
            int last = Version / 7 + 1;
            // Their middles are evenly spaced back from the far edge by an even step. 32 is the one version whose step is not that of the rule (Annex E).
            int step = Version == 32 ? 26 : (Size - 13 + 2 * last - 1) / (2 * last) * 2;
            int At(int i) => i == 0 ? 6 : Size - 7 - (last - i) * step;
            for (int i = 0; i <= last; i++)
                for (int j = 0; j <= last; j++)
                    if ((i, j) != (0, 0) && (i, j) != (0, last) && (i, j) != (last, 0)) SetRings(At(i), At(j), 2);   // no room beside a finder
        }
        if (Version < 7) return;
        int rest = Version;
        for (int i = 0; i < 12; i++) rest = rest << 1 ^ (rest >> 11) * 0x1F25;
        int bits = Version << 12 | rest;
        for (int i = 0; i < 18; i++)
        {
            bool dark = (bits >> i & 1) != 0;
            Set(Size - 11 + i % 3, i / 3, dark);
            Set(i / 3, Size - 11 + i % 3, dark);
        }
    }

    /// <summary>A finder with its light border (a radius of 4) or an alignment pattern (2), as rings around a middle.</summary>
    private void SetRings(int middleX, int middleY, int radius)
    {
        for (int y = -radius; y <= radius; y++)
            for (int x = -radius; x <= radius; x++)
            {
                int ring = Math.Max(Math.Abs(x), Math.Abs(y));
                Set(middleX + x, middleY + y, radius == 4 ? ring is not (2 or 4) : ring != 1);
            }
    }

    /// <summary>Writes the level and the pattern (6.9): once around the finder at the top left, and once divided between the other two.</summary>
    private void SetFormat(QrErrorCorrection level, int mask)
    {
        // The standard numbers the levels M, L, H, Q.
        int data = ((int)level ^ 1) << 3 | mask, rest = data;
        for (int i = 0; i < 10; i++) rest = rest << 1 ^ (rest >> 9) * 0x537;
        int bits = (data << 10 | rest) ^ 0x5412;
        for (int i = 0; i < 15; i++)
        {
            bool dark = (bits >> i & 1) != 0;
            if (i < 8) { Set(8, i < 6 ? i : i + 1, dark); Set(Size - 1 - i, 8, dark); }
            else { Set(i == 8 ? 7 : 14 - i, 8, dark); Set(8, Size - 15 + i, dark); }
        }
        Set(8, Size - 8, true);
    }

    /// <summary>Fills what is not fixed, two columns at a time from the right, up and down in turn (6.7.3). A few squares can be left, and stay light.</summary>
    private void SetData(byte[] all)
    {
        int bit = 0;
        bool up = true;
        for (int right = Size - 1; right > 0; right -= 2, up = !up)
        {
            if (right == 6) right--;   // the line of alternating squares
            for (int i = 0; i < Size; i++)
            {
                int y = up ? Size - 1 - i : i;
                for (int x = right; x > right - 2; x--)
                {
                    if (_fixed[y * Size + x] || bit == all.Length * 8) continue;
                    _dark[y * Size + x] = (all[bit >> 3] >> 7 - (bit & 7) & 1) != 0;
                    bit++;
                }
            }
        }
    }

    /// <summary>Turns the squares of the data that a pattern covers from dark to light and back (6.8.1).</summary>
    private void Turn(int mask)
    {
        for (int y = 0, at = 0; y < Size; y++)
            for (int x = 0; x < Size; x++, at++)
                if (!_fixed[at])
                    _dark[at] ^= mask switch
                    {
                        0 => (x + y) % 2 == 0,
                        1 => y % 2 == 0,
                        2 => x % 3 == 0,
                        3 => (x + y) % 3 == 0,
                        4 => (y / 2 + x / 3) % 2 == 0,
                        5 => x * y % 2 + x * y % 3 == 0,
                        6 => (x * y % 2 + x * y % 3) % 2 == 0,
                        _ => ((x + y) % 2 + x * y % 3) % 2 == 0,
                    };
    }

    /// <summary>
    /// What makes the code hard to read, in points (6.8.2): runs of one shade, blocks of two by two, what looks like a finder, and a share of
    /// dark squares far from half.
    /// </summary>
    private int Penalty()
    {
        int points = 0, dark = 0;
        foreach (var (along, across) in new[] { (1, Size), (Size, 1) })
            for (int line = 0; line < Size; line++)
            {
                int run = 0, last = 0;
                bool shade = false;
                for (int i = 0; i < Size; i++)
                {
                    bool now = _dark[line * across + i * along];
                    if (i > 0 && now == shade) run++;
                    else (shade, run) = (now, 1);
                    if (run == 5) points += 3;
                    else if (run > 5) points++;
                    last = (last << 1 | (now ? 1 : 0)) & 0x7FF;
                    if (i >= 10 && last is 0b10111010000 or 0b00001011101) points += 40;
                }
            }
        for (int y = 0, at = 0; y < Size; y++)
            for (int x = 0; x < Size; x++, at++)
            {
                bool now = _dark[at];
                if (now) dark++;
                if (x + 1 < Size && y + 1 < Size && now == _dark[at + 1] && now == _dark[at + Size] && now == _dark[at + Size + 1]) points += 3;
            }
        // Ten points for each whole 5% away from half.
        return points + Math.Abs(dark * 20 - _dark.Length * 10) / _dark.Length * 10;
    }

    // ---- the drawing -------------------------------------------------------------------------

    /// <summary>
    /// Writes the dark squares as one path, a rectangle for each run of them in a row, in whole numbers from the top left corner of
    /// the code, and fills it. In one path viewers show no light lines between rectangles that touch; filled one by one they do.
    /// </summary>
    public void Fill(StringBuilder content)
    {
        for (int y = 0; y < Size; y++)
            for (int x = 0; x < Size; x++)
            {
                if (!this[x, y]) continue;
                int start = x;
                while (x < Size && this[x, y]) x++;
                content.Append(start).Append(' ').Append(y).Append(' ').Append(x - start).Append(" 1 re\n");
            }
        content.Append("f\n");
    }
}
