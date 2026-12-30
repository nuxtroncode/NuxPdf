using System.Globalization;
using System.Text;

namespace NuxPdf.Barcodes;

/// <summary>
/// The dark and light squares of a Data Matrix with the error correction ECC 200, made from a text. Written from the tables and the example in GS1's free documents
/// and from Wikipedia's description; the standard, ISO/IEC 16022, was not read. Two programs that share no code with NuxPdf read every size.
/// </summary>
internal sealed class DataMatrix
{
    /// <summary>The light border that a reader needs around the code, in squares.</summary>
    public const int QuietZone = 1;

    // Rows and columns, the regions down and across, the bytes of data and of correction, and the blocks they are divided into (GS1 General Specifications,
    // Tables 5-32 and 5-33). The largest square, 144, is left out: those documents do not say in which order its correction stands.
    internal static readonly (int Rows, int Columns, int Down, int Across, int Data, int Correction, int Blocks)[] Sizes =
    [
        (10, 10, 1, 1, 3, 5, 1), (12, 12, 1, 1, 5, 7, 1), (14, 14, 1, 1, 8, 10, 1), (16, 16, 1, 1, 12, 12, 1), (18, 18, 1, 1, 18, 14, 1), (20, 20, 1, 1, 22, 18, 1),
        (22, 22, 1, 1, 30, 20, 1), (24, 24, 1, 1, 36, 24, 1), (26, 26, 1, 1, 44, 28, 1), (32, 32, 2, 2, 62, 36, 1), (36, 36, 2, 2, 86, 42, 1), (40, 40, 2, 2, 114, 48, 1),
        (44, 44, 2, 2, 144, 56, 1), (48, 48, 2, 2, 174, 68, 1), (52, 52, 2, 2, 204, 84, 2), (64, 64, 4, 4, 280, 112, 2), (72, 72, 4, 4, 368, 144, 4), (80, 80, 4, 4, 456, 192, 4),
        (88, 88, 4, 4, 576, 224, 4), (96, 96, 4, 4, 696, 272, 4), (104, 104, 4, 4, 816, 336, 6), (120, 120, 6, 6, 1050, 408, 6), (132, 132, 6, 6, 1304, 496, 8),
        (8, 18, 1, 1, 5, 7, 1), (8, 32, 1, 2, 10, 11, 1), (12, 26, 1, 1, 16, 14, 1), (12, 36, 1, 2, 22, 18, 1), (16, 36, 1, 2, 32, 24, 1), (16, 48, 1, 2, 49, 28, 1),
    ];
    private const int MostSquare = 1304, MostRectangular = 49;

    public string Text { get; }
    public bool Gs1 { get; }
    public int Rows { get; }
    public int Columns { get; }
    private readonly bool[] _dark;

    /// <summary>Whether a square is dark, counted from the top left corner; false in the border.</summary>
    public bool IsDark(int x, int y) => (uint)x < (uint)Columns && (uint)y < (uint)Rows && _dark[y * Columns + x];

    /// <exception cref="ArgumentException">The text is empty, too long, or not GS1 content where that is asked for.</exception>
    public DataMatrix(string text, bool gs1, bool rectangular, string parameter)
    {
        ArgumentNullException.ThrowIfNull(text, parameter);
        (Text, Gs1) = (text, gs1);
        if (text.Length == 0) throw new ArgumentException("The text of a Data Matrix is empty.", parameter);
        int most = rectangular ? MostRectangular : MostSquare;
        // Two digits take a byte, and nothing takes less. Refused before anything goes through a long text.
        if (!gs1 && text.Length > 2 * most) throw TooLong((text.Length + 1) / 2, most, rectangular, parameter);
        var (data, endsInTriple) = Bytes(text, gs1, parameter);
        // At the very end of a code the way back to ASCII is left out.
        int needed = data.Count, without = endsInTriple ? needed - 1 : needed;
        var size = Sizes.FirstOrDefault(s => s.Rows != s.Columns == rectangular && (s.Data >= needed || s.Data == without));
        if (size.Rows == 0) throw TooLong(without, most, rectangular, parameter);
        if (size.Data == without && without < needed) data.RemoveAt(needed - 1);
        if (data.Count < size.Data) data.Add(129);
        while (data.Count < size.Data)
        {
            int pad = 129 + 149 * (data.Count + 1) % 253 + 1;
            data.Add((byte)(pad > 254 ? pad - 254 : pad));
        }
        (Rows, Columns) = (size.Rows, size.Columns);
        _dark = new bool[Rows * Columns];
        Draw(WithCorrection(data, size.Correction, size.Blocks), size.Down, size.Across);
    }

    /// <summary>The data for a text, before it is filled up, and whether it ends with the way back from C40 or Text to ASCII.</summary>
    internal static (List<byte> Data, bool EndsInTriple) Bytes(string text, bool gs1 = false, string parameter = "text")
    {
        string content = gs1 ? Gs1Text.Read(text, parameter) : text;
        var data = new List<byte>();
        byte[] bytes;
        if (content.All(c => c < 256)) bytes = Encoding.Latin1.GetBytes(content);   // what a reader takes the bytes for, unless it is told otherwise
        else
        {
            for (int i = 0; i < content.Length; i++)
            {
                if (!char.IsSurrogate(content[i])) continue;
                if (i + 1 == content.Length || !char.IsSurrogatePair(content[i], content[i + 1]))
                    throw new ArgumentException($"The text of a Data Matrix has half a character at index {i}. Was the text cut there?", parameter);
                i++;
            }
            bytes = Encoding.UTF8.GetBytes(content);
            data.AddRange([241, 27]);   // it is UTF-8 (ECI 26)
        }
        if (gs1) data.Add(232);
        return (data, Encode(bytes, gs1, data));
    }

    private static ArgumentException TooLong(int needed, int most, bool rectangular, string parameter) => new(string.Create(CultureInfo.InvariantCulture,
        $"The text is too long for a {(rectangular ? "rectangular " : "")}Data Matrix: it takes {needed:N0} bytes or more in a code, and the largest has room for {most:N0}. {(rectangular ? "A square one has room for more." : "Put an address where the content is into the code instead.")}"), parameter);

    // ---- the text ----------------------------------------------------------------------------

    /// <summary>The numbers of a byte in the way C40, or Text, which has small and capital letters the other way round; three of them take two bytes.</summary>
    private static int[] Numbers(byte b, bool gs1, bool small)
    {
        if (gs1 && b == Gs1Text.Separator) return [1, 27];
        if (b >= 128) return [1, 30, .. Numbers((byte)(b - 128), false, small)];
        char c = (char)b;
        if (small && char.IsAsciiLetter(c)) c = (char)(c ^ 32);
        return c switch
        {
            ' ' => [3],
            >= '0' and <= '9' => [c - '0' + 4],
            >= 'A' and <= 'Z' => [c - 'A' + 14],
            < ' ' => [0, c],
            <= '/' => [1, c - '!'],
            <= '@' => [1, c - ':' + 15],
            <= '_' => [1, c - '[' + 22],
            _ => [2, c - '`'],
        };
    }

    private const int Ascii = 0, C40 = 1, SmallText = 2, Raw = 3;

    /// <summary>
    /// Writes the bytes in as little room as four of the ways of the standard take: ASCII, where two digits are one byte, C40, Text and raw bytes. From the end to
    /// the start it knows the least for each place, and each way starts and ends in ASCII. (X12 and EDIFACT are left out: C40 is as good for nearly all texts.)
    /// </summary>
    /// <returns>Whether the last byte is the way back from C40 or Text to ASCII.</returns>
    private static bool Encode(byte[] text, bool gs1, List<byte> data)
    {
        int n = text.Length;
        const int never = int.MaxValue / 2;
        // least[i]: from byte i to the end when i begins in ASCII. For C40 and Text the numbers modulo three are kept too, and a run ends only at zero.
        var least = new int[n + 1];
        var packed = new int[n + 1, 2, 3];
        var raw = new int[n + 1];
        var choice = new int[n + 1];
        var stay = new bool[n + 1, 4];
        for (int way = 0; way < 2; way++) packed[n, way, 1] = packed[n, way, 2] = never;
        packed[n, 0, 0] = packed[n, 1, 0] = 1;
        for (int i = n - 1; i >= 0; i--)
        {
            bool pair = i + 1 < n && char.IsAsciiDigit((char)text[i]) && char.IsAsciiDigit((char)text[i + 1]);
            // least[i] is needed by the runs that end before i, and is worked out from those that begin at i.
            int best = pair ? 1 + least[i + 2] : (text[i] < 128 ? 1 : 2) + least[i + 1];
            for (int way = 0; way < 2; way++)
            {
                int count = Numbers(text[i], gs1, way == 1).Length;
                for (int before = 0; before < 3; before++)
                {
                    int after = before + count;
                    packed[i, way, before] = Math.Min(never, after / 3 * 2 + packed[i + 1, way, after % 3]);
                }
                if (1 + packed[i, way, 0] < best) (best, choice[i]) = (1 + packed[i, way, 0], way + 1);
            }
            // A separator has no place among raw bytes.
            raw[i] = gs1 ? never : 1 + raw[i + 1];
            if (raw[i + 1] > least[i + 1]) raw[i] = gs1 ? never : 1 + least[i + 1];
            if (2 + raw[i] + (n - i > 249 ? 1 : 0) < best) (best, choice[i]) = (2 + raw[i] + (n - i > 249 ? 1 : 0), Raw);
            stay[i, Raw] = i + 1 < n && raw[i + 1] <= least[i + 1];
            least[i] = best;
            // A run of C40 or Text that is at a whole triple here can go back to ASCII, for a byte.
            for (int way = 0; way < 2; way++)
            {
                stay[i, way + 1] = packed[i, way, 0] <= 1 + least[i];
                packed[i, way, 0] = Math.Min(packed[i, way, 0], 1 + least[i]);
            }
        }
        for (int i = 0; i < n;)
        {
            switch (choice[i])
            {
                case Ascii:
                    if (i + 1 < n && char.IsAsciiDigit((char)text[i]) && char.IsAsciiDigit((char)text[i + 1])) { data.Add((byte)(130 + (text[i] - '0') * 10 + text[i + 1] - '0')); i += 2; break; }
                    if (gs1 && text[i] == Gs1Text.Separator) data.Add(232);
                    else if (text[i] < 128) data.Add((byte)(text[i] + 1));
                    else data.AddRange([235, (byte)(text[i] - 127)]);
                    i++;
                    break;
                case Raw:
                    int end = i + 1;
                    while (end < n && stay[end - 1, Raw]) end++;
                    data.Add(231);
                    void Hidden(int value) => data.Add((byte)(value + 149 * (data.Count + 1) % 255 + 1));
                    if (end - i > 249) Hidden((end - i) / 250 + 249);
                    Hidden(end - i > 249 ? (end - i) % 250 : end - i);
                    for (; i < end; i++) Hidden(text[i]);
                    break;
                default:
                    int now = choice[i];
                    data.Add(now == C40 ? (byte)230 : (byte)239);
                    var numbers = new List<int>();
                    do
                    {
                        numbers.AddRange(Numbers(text[i++], gs1, now == SmallText));
                        for (; numbers.Count >= 3; numbers.RemoveRange(0, 3))
                        {
                            int value = numbers[0] * 1600 + numbers[1] * 40 + numbers[2] + 1;
                            data.AddRange([(byte)(value >> 8), (byte)value]);
                        }
                    }
                    while (i < n && (numbers.Count > 0 || stay[i, now]));
                    data.Add(254);
                    if (i == n) return true;
                    break;
            }
        }
        return false;
    }

    // ---- error correction --------------------------------------------------------------------

    private static readonly byte[] Power = new byte[510], PowerOf = new byte[256];

    static DataMatrix()
    {
        for (int i = 0, x = 1; i < 255; i++)
        {
            Power[i] = Power[i + 255] = (byte)x;
            PowerOf[x] = (byte)i;
            x <<= 1;
            if (x > 255) x ^= 0x12D;   // x^8 + x^5 + x^3 + x^2 + 1
        }
    }

    /// <summary>Works out the correction of each block (Reed-Solomon) and puts it behind the data. The blocks take the bytes in turn.</summary>
    internal static byte[] WithCorrection(List<byte> data, int correction, int blocks)
    {
        int count = correction / blocks;
        var divisor = new byte[count + 1];
        divisor[0] = 1;
        for (int i = 1; i <= count; i++)
            for (int j = i; j > 0; j--)
                if (divisor[j - 1] != 0) divisor[j] ^= Power[PowerOf[divisor[j - 1]] + i];
        byte[] all = [.. data, .. new byte[correction]];
        for (int block = 0; block < blocks; block++)
        {
            var rest = new byte[count + 1];
            for (int i = block; i < data.Count; i += blocks)
            {
                int factor = all[i] ^ rest[0];
                for (int j = 0; j < count; j++) rest[j] = (byte)(rest[j + 1] ^ (factor == 0 ? 0 : Power[PowerOf[factor] + PowerOf[divisor[j + 1]]]));
            }
            for (int i = 0; i < count; i++) all[data.Count + i * blocks + block] = rest[i];
        }
        return all;
    }

    // ---- the squares -------------------------------------------------------------------------

    private void Draw(byte[] all, int down, int across)
    {
        int high = Rows / down, wide = Columns / across;   // a region with its frame: dark at the left and the bottom, dark and light in turn at the top and the right
        for (int y = 0; y < Rows; y++)
            for (int x = 0; x < Columns; x++)
                _dark[y * Columns + x] = x % wide == 0 || y % high == high - 1 || y % high == 0 && x % wide % 2 == 0 || x % wide == wide - 1 && y % high % 2 == 1;
        int rows = Rows - 2 * down, columns = Columns - 2 * across;
        var places = Places(rows, columns);
        for (int y = 0; y < rows; y++)
            for (int x = 0; x < columns; x++)
            {
                int place = places[y * columns + x];
                // Four squares at the bottom right are left over in some sizes: two of them are dark.
                bool dark = place < 0 ? (x + y) % 2 == (rows + columns) % 2 : (all[place >> 3] >> 7 - (place & 7) & 1) != 0;
                _dark[(y + y / (high - 2) * 2 + 1) * Columns + x + x / (wide - 2) * 2 + 1] = dark;
            }
    }

    /// <summary>Which bit, counted from the first of the first byte, has its place in each square of the data; -1 for one that is left over.</summary>
    internal static int[] Places(int rows, int columns)
    {
        var places = new int[rows * columns];
        Array.Fill(places, -1);
        int next = 0;
        // A square that is off the top or the left comes in at the other side, moved along so that the pattern goes on.
        void Put(int y, int x, int bit)
        {
            if (y < 0) (y, x) = (y + rows, x + 4 - (rows + 4) % 8);
            if (x < 0) (y, x) = (y + 4 - (columns + 4) % 8, x + columns);
            places[y * columns + x] = next * 8 + bit;
        }
        // The usual shape of a byte: two squares, three and three, the last of which is at this place.
        void Shape(int y, int x)
        {
            ReadOnlySpan<int> at = [-2, -2, -2, -1, -1, -2, -1, -1, -1, 0, 0, -2, 0, -1, 0, 0];
            for (int bit = 0; bit < 8; bit++) Put(y + at[2 * bit], x + at[2 * bit + 1], bit);
            next++;
        }
        // The four shapes a byte can have that is divided among the corners. Numbers below 0 count from the far edge.
        void Corners(params ReadOnlySpan<int> at)
        {
            for (int bit = 0; bit < 8; bit++) Put(at[2 * bit] < 0 ? at[2 * bit] + rows : at[2 * bit], at[2 * bit + 1] < 0 ? at[2 * bit + 1] + columns : at[2 * bit + 1], bit);
            next++;
        }
        int row = 4, column = 0;
        while (row < rows || column < columns)
        {
            if (row == rows && column == 0) Corners(-1, 0, -1, 1, -1, 2, 0, -2, 0, -1, 1, -1, 2, -1, 3, -1);
            if (row == rows - 2 && column == 0 && columns % 4 != 0) Corners(-3, 0, -2, 0, -1, 0, 0, -4, 0, -3, 0, -2, 0, -1, 1, -1);
            if (row == rows - 2 && column == 0 && columns % 8 == 4) Corners(-3, 0, -2, 0, -1, 0, 0, -2, 0, -1, 1, -1, 2, -1, 3, -1);
            if (row == rows + 4 && column == 2 && columns % 8 == 0) Corners(-1, 0, -1, -1, 0, -3, 0, -2, 0, -1, 1, -3, 1, -2, 1, -1);
            // Up to the right, and down to the left again.
            for (; row >= 0 && column < columns; row -= 2, column += 2)
                if (row < rows && column >= 0 && places[row * columns + column] < 0) Shape(row, column);
            (row, column) = (row + 1, column + 3);
            for (; row < rows && column >= 0; row += 2, column -= 2)
                if (row >= 0 && column < columns && places[row * columns + column] < 0) Shape(row, column);
            (row, column) = (row + 3, column + 1);
        }
        return places;
    }

    /// <summary>Writes the dark squares as one path and fills it, as <see cref="QrCode.Fill"/> does.</summary>
    public void Fill(StringBuilder content)
    {
        for (int y = 0; y < Rows; y++)
            for (int x = 0; x < Columns; x++)
            {
                if (!IsDark(x, y)) continue;
                int start = x;
                while (IsDark(x, y)) x++;
                content.Append(start).Append(' ').Append(y).Append(' ').Append(x - start).Append(" 1 re\n");
            }
        content.Append("f\n");
    }
}
