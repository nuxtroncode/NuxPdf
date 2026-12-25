using System.Buffers;
using System.Buffers.Binary;

namespace NuxPdf.Fonts;

/// <summary>
/// The list of character identifiers (CIDs) of a font whose PostScript outlines are CID-keyed, as those of many
/// fonts for Chinese, Japanese and Korean are: which CID each glyph of the font has.
/// </summary>
/// <remarks>
/// <para>
/// A PDF names a character of an embedded CFF font by a number, and what the number is depends on the font (ISO
/// 32000-1, 9.7.4.2). When the font's Top DICT has the operator ROS, the number is a CID, which the viewer looks up in the
/// font's charset to find the glyph. Without that operator it is the number of the glyph itself. The two are the
/// same only in a font that holds its characters from CID 0 on without a gap; a font for one region that is cut out
/// of a larger one is not such a font.
/// </para>
/// <para>
/// The format of the table is that of Adobe Technical Note 5176. Its charset is checked when the font is registered and
/// when it is loaded: it has to give every glyph a CID, and no two glyphs the same one, because a viewer could then
/// draw either. The work goes with the number of glyphs, of which a font has 65,535 at the most. The list itself,
/// two bytes for each glyph, is made when text is first written with the font.
/// </para>
/// </remarks>
internal sealed class CidCharset
{
    /// <summary>The longest Top DICT that is read. Real ones are below a hundred bytes or a little above.</summary>
    internal const int MostBytesInATopDict = 1 << 16;
    /// <summary>How many glyphs the charset that a font has without naming one (ISOAdobe) holds: the numbers 0 to 228, in order.</summary>
    private const int GlyphsOfTheFirstPredefinedCharset = 229;

    private readonly FontBytes _data;
    private readonly (long Offset, long Length) _table;
    private readonly long _charset;
    private readonly int _glyphs;
    // Any number of threads may use one font. Two that make the list at once make the same one.
    private ushort[]? _cids;

    private CidCharset(FontBytes data, (long Offset, long Length) table, long charset, int glyphs) =>
        (_data, _table, _charset, _glyphs) = (data, table, charset, glyphs);

    /// <summary>The CID of a glyph of the font.</summary>
    public int CidOf(int glyph)
    {
        var cids = Volatile.Read(ref _cids);
        if (cids is null)
        {
            cids = new ushort[_glyphs];
            Fill(_data, _table, _charset, cids);
            Volatile.Write(ref _cids, cids);
        }
        return cids[glyph];
    }

    /// <summary>Finds and checks the charset of a font with PostScript outlines.</summary>
    /// <param name="data">The font file. It is read a piece at a time, so the outlines are not read.</param>
    /// <param name="table">Where its 'CFF ' table is. The table lies inside the file.</param>
    /// <param name="glyphs">How many glyphs the font has by its 'maxp' table.</param>
    /// <returns>Null where the code of a glyph is the glyph's number: the font is not CID-keyed, or every CID is the number of its glyph.</returns>
    /// <exception cref="PdfNotSupportedException">The table is damaged. The message is the reason.</exception>
    public static CidCharset? Read(FontBytes data, (long Offset, long Length) table, int glyphs)
    {
        var (cidKeyed, charsetGiven, outlinesGiven) = ReadTopDict(data, table);
        if (!cidKeyed) return null;

        long charset = Place(charsetGiven, "charset"), outlines = Place(outlinesGiven, "outlines");
        int outlineCount = Number(data, table, outlines, 2);
        if (outlineCount != glyphs || glyphs == 0)
            throw Damaged($"it has the outlines of {FontTable.Number(outlineCount)} glyphs, and the font says it has {FontTable.Number(glyphs)} glyphs.");
        if (charset is >= 0 and <= 2)
        {
            // The first of the charsets that a font can name without holding them gives each glyph its own number. The other
            // two are lists of glyph names for Latin text, which say nothing about CIDs.
            if (charset == 0 && glyphs <= GlyphsOfTheFirstPredefinedCharset) return null;
            throw Damaged($"its characters go by identifiers, and it names a charset for them (number {charset}) that does not have those of its {FontTable.Number(glyphs)} glyphs.");
        }

        ushort[] cids = ArrayPool<ushort>.Shared.Rent(glyphs);
        byte[] seen = ArrayPool<byte>.Shared.Rent(1 << 13);   // a bit for each CID there can be
        try
        {
            var list = cids.AsSpan(0, glyphs);
            Fill(data, table, charset, list);
            seen.AsSpan(0, 1 << 13).Clear();
            bool same = true;
            for (int glyph = 0; glyph < list.Length; glyph++)
            {
                int cid = list[glyph], bit = 1 << (cid & 7);
                if ((seen[cid >> 3] & bit) != 0) throw Damaged($"two of its glyphs have the character identifier {FontTable.Number(cid)}.");
                seen[cid >> 3] |= (byte)bit;
                same &= cid == glyph;
            }
            return same ? null : new CidCharset(data, table, charset, glyphs);
        }
        finally
        {
            ArrayPool<ushort>.Shared.Return(cids);
            ArrayPool<byte>.Shared.Return(seen);
        }

        long Place(long? given, string what) => given is >= 0 && given < table.Length ? given.Value
            : throw Damaged($"its Top DICT gives {(given is { } place ? "byte " + FontTable.Number(place) : "no whole number")} as the place of its {what}, and it is {FontTable.Number(table.Length)} bytes long.");
    }

    /// <summary>
    /// Reads the CID of every glyph out of the charset. The charset does not name glyph 0, the one for a character
    /// that is missing: its CID is 0.
    /// </summary>
    private static void Fill(FontBytes data, (long Offset, long Length) table, long charset, Span<ushort> cids)
    {
        cids[0] = 0;
        int format = Number(data, table, charset, 1);
        if (format > 2) throw Damaged($"its charset has the format {format}. The formats are 0, 1 and 2.");
        // Format 0 has two bytes for each glyph. In the others an entry is a first CID and how many CIDs after it
        // belong to the glyphs that follow, in one byte or in two; it stands for one glyph at least.
        int size = 2 + format;
        long start = charset + 1;
        int length = (int)Math.Min(table.Length - start, (long)size * (cids.Length - 1));
        byte[] buffer = ArrayPool<byte>.Shared.Rent(Math.Max(1, length));
        try
        {
            var bytes = buffer.AsSpan(0, length);
            data.Read(table.Offset + start, bytes);
            int at = 0;
            for (int glyph = 1; glyph < cids.Length; at += size)
            {
                if (at + size > length) throw FontTable.CutShort("CFF ", start + at, table.Length);
                int first = BinaryPrimitives.ReadUInt16BigEndian(bytes[at..]);
                int more = format switch { 0 => 0, 1 => bytes[at + 2], _ => BinaryPrimitives.ReadUInt16BigEndian(bytes[(at + 2)..]) };
                // The last range may reach past the last glyph; what it says of glyphs that are not there does not count.
                int last = first + Math.Min(more, cids.Length - 1 - glyph);
                if (last > 0xFFFF) throw Damaged($"its charset has the character identifier {FontTable.Number(last)}, and the highest there can be is 65,535.");
                for (int cid = first; cid <= last; cid++) cids[glyph++] = (ushort)cid;
            }
        }
        finally { ArrayPool<byte>.Shared.Return(buffer); }
    }

    /// <summary>
    /// What the Top DICT of the font says: whether the font is CID-keyed, where its charset is (0 when it does not
    /// say) and where its outlines are. The places are as the font gives them, null for one that is no whole number.
    /// </summary>
    private static (bool CidKeyed, long? Charset, long? Outlines) ReadTopDict(FontBytes data, (long Offset, long Length) table)
    {
        int version = Number(data, table, 0, 1);
        if (version != 1) throw new PdfNotSupportedException($"The font's 'CFF ' table has the version {version}. Only version 1 is read.");
        // The header says how long it is. A list of names follows it, and then the list of Top DICTs, of which an
        // OpenType font has one.
        var names = ReadIndex(data, table, Number(data, table, 2, 1));
        var dicts = ReadIndex(data, table, names.End);
        if (dicts.Count == 0) throw Damaged("it holds no font.");
        if (dicts.FirstLength > MostBytesInATopDict)
            throw Damaged($"its Top DICT is {FontTable.Number(dicts.FirstLength)} bytes long. One of more than {FontTable.Number(MostBytesInATopDict)} bytes is not read.");

        int length = (int)dicts.FirstLength;
        byte[] buffer = ArrayPool<byte>.Shared.Rent(Math.Max(1, length));
        try
        {
            var dict = buffer.AsSpan(0, length);
            data.Read(table.Offset + dicts.First, dict);
            bool cidKeyed = false;
            long? charset = 0, outlines = null;
            // The number before an operator is what belongs to it. Null when there is none, or when it is not a whole number.
            long? number = null;
            int at = 0;
            while (at < length)
            {
                int b = dict[at];
                int size = b switch { 12 or (>= 247 and <= 254) => 2, 28 => 3, 29 => 5, _ => 1 };
                if (at + size > length) throw Damaged("its Top DICT ends in the middle of an entry.");
                switch (b)
                {
                    case 28: number = BinaryPrimitives.ReadInt16BigEndian(dict[(at + 1)..]); break;
                    case 29: number = BinaryPrimitives.ReadInt32BigEndian(dict[(at + 1)..]); break;
                    case 30:
                        // A number with a decimal point: two signs to a byte, of which 15 is the end.
                        do
                        {
                            if (at + size >= length) throw Damaged("its Top DICT ends in the middle of an entry.");
                            b = dict[at + size++];
                        }
                        while ((b & 0x0F) != 0x0F && b >> 4 != 0x0F);
                        number = null;
                        break;
                    case >= 32 and <= 246: number = b - 139; break;
                    case >= 247 and <= 250: number = (b - 247) * 256 + dict[at + 1] + 108; break;
                    case >= 251 and <= 254: number = -(b - 251) * 256 - dict[at + 1] - 108; break;
                    case <= 21:
                        if (b == 12 && dict[at + 1] == 30) cidKeyed = true;   // ROS
                        else if (b == 15) charset = number;
                        else if (b == 17) outlines = number;
                        number = null;
                        break;
                    default: throw Damaged($"its Top DICT has the byte {b} where an entry starts, which has no meaning there.");
                }
                at += size;
            }
            return (cidKeyed, charset, outlines);
        }
        finally { ArrayPool<byte>.Shared.Return(buffer); }
    }

    /// <summary>A list of pieces of any length (an INDEX): how many there are, where the first is, and where the list ends.</summary>
    private static (int Count, long First, long FirstLength, long End) ReadIndex(FontBytes data, (long Offset, long Length) table, long at)
    {
        int count = Number(data, table, at, 2);
        if (count == 0) return (0, 0, 0, at + 2);
        int size = Number(data, table, at + 2, 1);
        if (size is < 1 or > 4) throw Damaged($"a list in it has places of {size} bytes. They have 1 to 4.");
        // The places are counted from the byte before the first piece.
        long places = at + 3, origin = places + (count + 1L) * size - 1;
        long first = (uint)Number(data, table, places, size), second = (uint)Number(data, table, places + size, size), last = (uint)Number(data, table, places + (long)count * size, size);
        if (first != 1 || second < first || last < second) throw Damaged("the pieces of a list in it do not follow one another.");
        if (origin + last > table.Length) throw FontTable.CutShort("CFF ", origin + last, table.Length);
        return (count, origin + first, second - first, origin + last);
    }

    /// <summary>A number of one to four bytes at a place in the table. One of four bytes comes with its sign.</summary>
    private static int Number(FontBytes data, (long Offset, long Length) table, long at, int size)
    {
        if (at < 0 || at + size > table.Length) throw FontTable.CutShort("CFF ", at, table.Length);
        Span<byte> bytes = stackalloc byte[4];
        bytes.Clear();
        data.Read(table.Offset + at, bytes[(4 - size)..]);
        return BinaryPrimitives.ReadInt32BigEndian(bytes);
    }

    private static PdfNotSupportedException Damaged(string found) => new FontTable(default, "CFF ").Damaged(found);
}
