/// <summary>
/// LZW data as a PDF holds it, written here from the description of the format (ISO 32000-1, 7.4.4), for tests of
/// what NuxPdf unpacks. NuxPdf has no part in making it: the library has no LZW writer. That this writer and the
/// library do not merely agree with each other is checked with an independent reader, in
/// <c>DamagedFileTests.AnIndependentReaderReadsLzwDataAsItIsUnpackedHere</c>.
/// </summary>
internal static class LzwData
{
    public const int Clear = 256, End = 257;

    /// <summary>Codes written one after the other, the first bit of each in the highest free bit of a byte.</summary>
    public sealed class Bits
    {
        private readonly List<byte> _bytes = new();
        private int _free;

        public void Write(int code, int width)
        {
            for (int bit = width - 1; bit >= 0; bit--)
            {
                if (_free == 0) { _bytes.Add(0); _free = 8; }
                if ((code >> bit & 1) != 0) _bytes[^1] |= (byte)(1 << (_free - 1));
                _free--;
            }
        }

        public byte[] ToArray() => _bytes.ToArray();
    }

    /// <summary>Packs data.</summary>
    /// <param name="early">Codes get wider one code early (/EarlyChange 1, which is what a file means that does not say) or as late as can be (0).</param>
    /// <param name="clearFirst">The data begins with the code that empties the table, as the format asks.</param>
    /// <param name="clearWhenFull">The table is emptied when it is full. Without that it stays as it is, and the rest is written with the codes it has.</param>
    /// <param name="end">The data ends with the code that ends it, as the format asks.</param>
    public static byte[] Pack(ReadOnlySpan<byte> data, bool early = true, bool clearFirst = true, bool clearWhenFull = true, bool end = true)
    {
        var bits = new Bits();
        var table = new Dictionary<(int Before, byte Last), int>();
        int next = 258, width = 9, current = -1;
        if (clearFirst) bits.Write(Clear, width);
        foreach (byte b in data)
        {
            if (current < 0) { current = b; continue; }
            if (table.TryGetValue((current, b), out int known)) { current = known; continue; }
            bits.Write(current, width);
            if (next < 4096) table[(current, b)] = next++;
            // The widest code that the next one written can be is next - 1. Early, a bit is added one code before that needs it.
            if (width < 12 && next - 1 + (early ? 1 : 0) >= 1 << width) width++;
            if (next == 4096 && clearWhenFull)
            {
                bits.Write(Clear, width);
                table.Clear();
                next = 258;
                width = 9;
            }
            current = b;
        }
        if (current >= 0)
        {
            bits.Write(current, width);
            // The last code counts like any other towards wider codes, though no code is made after it: the
            // reader, which makes each code one step after the writer, makes one here.
            if (width < 12 && next + (early ? 1 : 0) >= 1 << width) width++;
        }
        if (end) bits.Write(End, width);
        return bits.ToArray();
    }

    /// <summary>
    /// The most that LZW data can unpack to for its length: after 3,838 codes that each stand for one zero more
    /// than the code before, the table is full, and its last code, for 3,839 zeros, is written again and again.
    /// </summary>
    public static byte[] Bomb(long unpacksTo)
    {
        var bits = new Bits();
        bits.Write(Clear, 9);
        bits.Write(0, 9);
        long written = 1;
        // The reader has made code 258 once it has read the second code: each code here is the one it makes next.
        for (int code = 258; code < 4096; code++)
        {
            bits.Write(code, code < 511 ? 9 : code < 1023 ? 10 : code < 2047 ? 11 : 12);
            written += code - 256;
        }
        for (; written < unpacksTo; written += 3839) bits.Write(4095, 12);
        bits.Write(End, 12);
        return bits.ToArray();
    }
}
