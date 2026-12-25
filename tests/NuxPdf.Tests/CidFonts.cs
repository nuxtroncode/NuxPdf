using System.Buffers.Binary;
using System.Text;

/// <summary>
/// Small OpenType fonts with PostScript outlines, made for the tests from the OpenType specification and Adobe Technical Notes
/// 5176 and 5177. Every glyph shows its own number: ten columns on the baseline, one for each bit from the lowest,
/// high where the bit is set and low where it is not. So a picture of a page says which glyph a viewer drew.
/// </summary>
/// <param name="Cids">The CID of each glyph from glyph 1 on. Glyph 0 is the one for a missing character, whose CID is 0.</param>
internal sealed record CidFont(params int[] Cids)
{
    public const int Bits = 10, Column = 60, Bar = 40, High = 700, Low = 200, FirstCharacter = 0x4E00;

    /// <summary>The format the charset is written in: 0, 1 or 2.</summary>
    public int Format { get; init; }
    /// <summary>False for a font without the operator ROS, whose charset is a list of numbers of names.</summary>
    public bool CidKeyed { get; init; } = true;
    /// <summary>The bytes of the charset, in place of the ones for <see cref="Cids"/>.</summary>
    public byte[]? Charset { get; init; }
    /// <summary>Where the Top DICT says the charset is, in place of where it is.</summary>
    public int? CharsetAt { get; init; }
    /// <summary>False for a Top DICT that does not name a charset.</summary>
    public bool NamesCharset { get; init; } = true;
    /// <summary>Whether the charset is the last thing in the table, so that nothing follows one that is cut off.</summary>
    public bool CharsetLast { get; init; }
    /// <summary>Where the Top DICT says the outlines are, in place of where they are.</summary>
    public int? OutlinesAt { get; init; }
    /// <summary>The names in the list at the start of the table. An OpenType font has one.</summary>
    public string[] Names { get; init; } = ["Columns"];
    /// <summary>How many bytes a place has in the two lists before the outlines, the names and the Top DICTs: 1 to 4.</summary>
    public int PlaceSize { get; init; } = 4;
    /// <summary>What stands in the Top DICT before everything else.</summary>
    public byte[] DictStart { get; init; } = [];
    /// <summary>What stands in the Top DICT after everything else.</summary>
    public byte[] DictEnd { get; init; } = [];
    /// <summary>How many glyphs the font says it has, in place of the number of its outlines.</summary>
    public int? GlyphsSaid { get; init; }
    /// <summary>The characters of the glyphs from 1 on, each higher than the one before. When null, those from <see cref="FirstCharacter"/> on.</summary>
    public string? Letters { get; init; }
    /// <summary>Whether glyph 1 is kerned closer to glyph 2, by 300 units.</summary>
    public bool Kerned { get; init; }

    public int Glyphs => Cids.Length + 1;

    /// <summary>The character of a glyph from 1 on.</summary>
    public static string Character(int glyph) => char.ConvertFromUtf32(FirstCharacter + glyph - 1);
    public static string Characters(params int[] glyphs) => string.Concat(glyphs.Select(Character));

    /// <summary>The advance width of a glyph in thousandths of an em. Glyphs that follow one another have different ones.</summary>
    public static int Width(int glyph) => 700 + glyph % 7 * 50;

    // ---- numbers -----------------------------------------------------------------------------------------

    private static byte[] U16(params int[] values) => values.SelectMany(value => new[] { (byte)(value >> 8), (byte)value }).ToArray();
    private static byte[] U32(uint value) => [(byte)(value >> 24), (byte)(value >> 16), (byte)(value >> 8), (byte)value];
    /// <summary>A number of a DICT in its longest form, so that a DICT is as long whatever its numbers are.</summary>
    public static byte[] DictNumber(int value) => [29, .. U32((uint)value)];
    /// <summary>A number of an outline.</summary>
    private static byte[] Short(int value) => [28, .. U16(value)];

    private static byte[] Index(IReadOnlyList<byte[]> pieces, int placeSize = 4)
    {
        if (pieces.Count == 0) return [0, 0];
        var made = new MemoryStream();
        made.Write(U16(pieces.Count));
        made.WriteByte((byte)placeSize);
        uint at = 1;
        made.Write(U32(at)[(4 - placeSize)..]);
        foreach (byte[] piece in pieces) made.Write(U32(at += (uint)piece.Length)[(4 - placeSize)..]);
        foreach (byte[] piece in pieces) made.Write(piece);
        return made.ToArray();
    }

    // ---- the CFF table -----------------------------------------------------------------------------------

    /// <summary>The charset of a list of CIDs in a format.</summary>
    public static byte[] CharsetOf(int[] cids, int format)
    {
        var made = new MemoryStream();
        made.WriteByte((byte)format);
        for (int i = 0; i < cids.Length;)
        {
            int run = 1, most = format switch { 0 => 1, 1 => 256, _ => 65536 };
            while (run < most && i + run < cids.Length && cids[i + run] == cids[i] + run) run++;
            made.Write(U16(cids[i]));
            if (format == 1) made.WriteByte((byte)(run - 1));
            if (format == 2) made.Write(U16(run - 1));
            i += run;
        }
        return made.ToArray();
    }

    private static byte[] Outline(int glyph)
    {
        var made = new MemoryStream();
        made.Write(Short(Width(glyph)));   // nominalWidthX is 0
        int x = 0, y = 0;
        for (int bit = 0; bit < Bits; bit++)
        {
            int height = (glyph >> bit & 1) != 0 ? High : Low;
            made.Write([.. Short(50 + bit * Column - x), .. Short(-y), 21]);                        // rmoveto
            made.Write([.. Short(height), .. Short(Bar), .. Short(-height), 7]);                    // vlineto: up, right, down
            (x, y) = (50 + bit * Column + Bar, 0);
        }
        made.WriteByte(14);   // endchar
        return made.ToArray();
    }

    /// <summary>The 'CFF ' table, and where its charset starts in it.</summary>
    public (byte[] Table, int CharsetAt) Cff()
    {
        // A font of very many glyphs has empty ones, so that it is not mostly outlines.
        byte[] outlines = Index(Enumerable.Range(0, Glyphs).Select(glyph => Glyphs > 1 << Bits ? [14] : Outline(glyph)).ToArray());
        byte[] charset = Charset ?? CharsetOf(Cids, Format);
        byte[] fontOfGlyph = [3, .. U16(1, 0), 0, .. U16(Glyphs)];   // FDSelect: every glyph is of font 0
        byte[] widths = [.. DictNumber(1000), 20, .. DictNumber(0), 21];
        // The name of a glyph is a number too: up to 390 a standard name, and from there on one of the table's own.
        byte[] strings = Index(CidKeyed ? ["Adobe"u8.ToArray(), "Identity"u8.ToArray()] : [.. Enumerable.Range(391, 1200).Select(name => Encoding.ASCII.GetBytes("g" + name))]);
        byte[] Head(int charsetAt, int selectAt, int outlinesAt, int fontsAt, int widthsAt)
        {
            byte[] top =
            [
                .. DictStart,
                // ROS: strings 391 and 392, the first two of the table's own, and the supplement 0.
                .. CidKeyed ? [248, 27, 248, 28, 139, 12, 30] : Array.Empty<byte>(),
                .. DictNumber(0), .. DictNumber(-200), .. DictNumber(1000), .. DictNumber(900), 5,
                .. NamesCharset ? [.. DictNumber(CharsetAt ?? charsetAt), 15] : Array.Empty<byte>(),
                .. DictNumber(OutlinesAt ?? outlinesAt), 17,
                .. CidKeyed ? [.. DictNumber(fontsAt), 12, 36, .. DictNumber(selectAt), 12, 37] : (byte[])[.. DictNumber(widths.Length), .. DictNumber(widthsAt), 18],
                .. DictEnd,
            ];
            return [1, 0, 4, 4, .. Index([.. Names.Select(Encoding.ASCII.GetBytes)], PlaceSize), .. Index([top], PlaceSize), .. strings, .. Index([])];
        }
        byte[] Fonts(int widthsAt) => Index([[.. DictNumber(widths.Length), .. DictNumber(widthsAt), 18]]);

        int start = Head(0, 0, 0, 0, 0).Length;
        int first = CharsetLast ? 0 : charset.Length;
        int select = start + first, outline = select + fontOfGlyph.Length, width = outline + outlines.Length, fonts = width + widths.Length;
        int list = CharsetLast ? fonts + Fonts(0).Length : start;
        byte[] body = [.. fontOfGlyph, .. outlines, .. widths, .. Fonts(width)];
        byte[] head = Head(list, select, outline, fonts, width);
        return (CharsetLast ? [.. head, .. body, .. charset] : [.. head, .. charset, .. body], list);
    }

    // ---- the font file ----------------------------------------------------------------------------------

    /// <summary>The font as a file.</summary>
    public byte[] File() => File(Cff().Table);

    /// <summary>The font as a file, with a 'CFF ' table of the caller's.</summary>
    public byte[] File(byte[] cff)
    {
        int glyphs = GlyphsSaid ?? Glyphs;
        // One run of characters, whose glyphs follow one another from 1 on, or a run for each character.
        (int First, int Last)[] runs = Letters is null ? [(FirstCharacter, FirstCharacter + Cids.Length - 1)] : [.. Letters.Select(letter => ((int)letter, (int)letter))];
        byte[] cmap = [.. U16(0, 1, 3, 10), .. U32(12), .. U16(12, 0), .. U32((uint)(16 + 12 * runs.Length)), .. U32(0), .. U32((uint)runs.Length),
            .. runs.SelectMany((run, i) => (byte[])[.. U32((uint)run.First), .. U32((uint)run.Last), .. U32((uint)i + 1)])];
        var texts = new MemoryStream();
        var records = new MemoryStream();
        foreach (var (id, text) in new[] { (1, "Columns"), (2, "Regular"), (4, "Columns"), (6, "Columns") })
        {
            byte[] bytes = Encoding.BigEndianUnicode.GetBytes(text);
            records.Write(U16(3, 1, 0x409, id, bytes.Length, (int)texts.Length));
            texts.Write(bytes);
        }
        var head = new byte[54];
        U32(0x00010000).CopyTo(head, 0);
        U32(0x5F0F3CF5).CopyTo(head, 12);
        U16(3, 1000).CopyTo(head, 16);
        U16(0, -200, 1000, 900).CopyTo(head, 36);
        U16(8, 2).CopyTo(head, 46);
        var tables = new SortedDictionary<string, byte[]>(StringComparer.Ordinal)
        {
            ["CFF "] = cff,
            ["cmap"] = cmap,
            ["name"] = [.. U16(0, 4, 6 + 48), .. records.ToArray(), .. texts.ToArray()],
            ["head"] = head,
            ["hhea"] = [.. U32(0x00010000), .. U16(880, -120, 0, 1000, 0, 0, 1000, 1, 0, 0, 0, 0, 0, 0, 0, Math.Max(1, glyphs))],
            ["hmtx"] = Enumerable.Range(0, Math.Max(1, glyphs)).SelectMany(glyph => U16(Width(glyph), 0)).ToArray(),
            ["maxp"] = [.. U32(0x00005000), .. U16(glyphs)],
            ["post"] = [.. U32(0x00030000), .. new byte[28]],
            // One pair in the oldest kind of kerning table.
            ["kern"] = Kerned ? U16(0, 1, 0, 20, 1, 1, 6, 0, 0, 1, 2, -300) : U16(0, 0),
        };
        var file = new MemoryStream();
        file.Write([.. "OTTO"u8, .. U16(tables.Count, 128, 3, 16 * tables.Count - 128)]);
        int at = 12 + 16 * tables.Count;
        foreach (var (tag, content) in tables)
        {
            byte[] padded = [.. content, .. new byte[-content.Length & 3]];
            uint sum = 0;
            for (int i = 0; i < padded.Length; i += 4) sum += BinaryPrimitives.ReadUInt32BigEndian(padded.AsSpan(i));
            file.Write([.. Encoding.ASCII.GetBytes(tag), .. U32(sum), .. U32((uint)at), .. U32((uint)content.Length)]);
            at += padded.Length;
        }
        foreach (byte[] content in tables.Values) file.Write([.. content, .. new byte[-content.Length & 3]]);
        return file.ToArray();
    }
}
