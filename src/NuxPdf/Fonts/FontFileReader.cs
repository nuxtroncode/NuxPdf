using System.Buffers;
using System.Buffers.Binary;
using System.Text;
using Microsoft.Win32.SafeHandles;

namespace NuxPdf.Fonts;

/// <summary>What one font of a font file says about itself: its names, its weight and whether it is italic.</summary>
/// <param name="Index">Which font of a collection file this is; 0 for a file that holds one font.</param>
/// <param name="Family">The family the font belongs to: its typographic family name, or its ordinary one when it has no other.</param>
/// <param name="OrdinaryFamily">
/// The ordinary family name: the name of the group of at most four faces (regular, bold, italic, bold italic)
/// that the font was made to be listed under. For "Noto Sans Light" that is "Noto Sans Light", not "Noto Sans".
/// </param>
/// <param name="Style">The style within <paramref name="Family"/>, such as "Light Italic".</param>
/// <param name="OrdinaryStyle">The style within <paramref name="OrdinaryFamily"/>: "Italic" for "Noto Sans Light Italic".</param>
/// <param name="FullName">The name of this one face, such as "Noto Sans Light Italic".</param>
/// <param name="FaceNames">
/// Every name that means this one face: its full name, its PostScript name, and family and style together, each
/// once. A name that is only the name of the family is not among them, unless the font has no other.
/// </param>
/// <param name="Weight">100 (thin) to 900 (black); 400 is regular and 700 bold. A face its font marks as bold counts as 700 at least.</param>
/// <param name="Width">1 (ultra-condensed) to 9 (ultra-expanded); 5 is normal.</param>
/// <param name="Italic">Whether the font marks itself as italic or oblique.</param>
/// <param name="Fingerprint">
/// A number that two fonts share when they are the same font, wherever they are stored: it is made from the
/// length and the checksum of every table, the header, the style table and the names that are read. Two fonts
/// of one name with different fingerprints are different fonts, such as two versions of one. A change to a
/// font that leaves all of these as they were is not seen.
/// </param>
/// <param name="Bold">For a font with all weights in one file: the weight of the bold face in it, and <paramref name="Weight"/> is that of the regular one. 0 for a font that has no bold face in its file.</param>
internal sealed record FontDescription(
    int Index, string Family, string OrdinaryFamily, string Style, string OrdinaryStyle, string FullName,
    IReadOnlyList<string> FaceNames, int Weight, int Width, bool Italic, ulong Fingerprint, int Bold = 0)
{
    /// <summary>
    /// True for a face of the four that the font itself lists under the family name: "Noto Sans Bold" is one of
    /// the four of "Noto Sans", "Noto Sans Black" is not.
    /// </summary>
    public bool IsOfTheFamilysFour => string.Equals(Family, OrdinaryFamily, StringComparison.OrdinalIgnoreCase);
}

/// <summary>The bytes of a font file, wherever they are, read a piece at a time.</summary>
internal abstract class FontBytes
{
    public abstract long Length { get; }

    /// <summary>Fills the buffer with the bytes that start at the position.</summary>
    /// <exception cref="PdfNotSupportedException">The bytes end before the buffer is full.</exception>
    public abstract void Read(long position, Span<byte> buffer);

    /// <summary>
    /// The bytes at a position without copying them, when they are in memory already. False when they have to
    /// be read into a buffer with <see cref="Read"/>.
    /// </summary>
    public virtual bool TryGet(long position, int length, out ReadOnlySpan<byte> bytes)
    {
        bytes = default;
        return false;
    }

    protected static PdfNotSupportedException CutShort() => new("The font file is cut short.");

    /// <summary>Bytes that are in memory already.</summary>
    public sealed class InMemory(byte[] bytes) : FontBytes
    {
        public override long Length => bytes.Length;

        public override void Read(long position, Span<byte> buffer)
        {
            if (position < 0 || position + buffer.Length > bytes.Length) throw CutShort();
            bytes.AsSpan((int)position, buffer.Length).CopyTo(buffer);
        }

        public override bool TryGet(long position, int length, out ReadOnlySpan<byte> piece)
        {
            if (position < 0 || length < 0 || position + length > bytes.Length) throw CutShort();
            piece = bytes.AsSpan((int)position, length);
            return true;
        }
    }

    /// <summary>A stream that can be read at any position, such as a resource of an assembly. It is read from where it stands.</summary>
    public sealed class OnStream(Stream stream) : FontBytes
    {
        private readonly long _start = stream.Position;

        public override long Length { get; } = stream.Length - stream.Position;

        public override void Read(long position, Span<byte> buffer)
        {
            if (position < 0 || position + buffer.Length > Length) throw CutShort();
            stream.Position = _start + position;
            try { stream.ReadExactly(buffer); }
            catch (EndOfStreamException) { throw CutShort(); }
        }
    }

    /// <summary>A file that is open for reading. Only the pieces that are asked for are read from it.</summary>
    public sealed class OnDisk(SafeFileHandle file) : FontBytes
    {
        public override long Length { get; } = RandomAccess.GetLength(file);

        public override void Read(long position, Span<byte> buffer)
        {
            if (position < 0 || position + buffer.Length > Length) throw CutShort();
            while (buffer.Length > 0)
            {
                int read = RandomAccess.Read(file, buffer, position);
                if (read <= 0) throw CutShort();
                position += read;
                buffer = buffer[read..];
            }
        }
    }
}

/// <summary>
/// What the header tables of one font say, after they have been checked. <see cref="FontFileReader"/> reads it
/// for a font that is registered, and <see cref="TrueTypeFontFace"/> for a font that is loaded.
/// </summary>
/// <param name="Cff">True for a font with PostScript outlines in a CFF table; false for TrueType outlines.</param>
/// <param name="Tables">Where each table is in the file, and how long. Every one lies inside the file.</param>
/// <param name="UnitsPerEm">The units of the font to one em.</param>
/// <param name="MacStyle">The style flags of the head table: 1 bold, 2 italic.</param>
/// <param name="LongGlyphIndex">For TrueType outlines: whether the glyph index has entries of four bytes, not of two.</param>
/// <param name="NumHMetrics">How many glyphs have an advance width of their own.</param>
/// <param name="NumGlyphs">How many glyphs the font has.</param>
/// <param name="Os2Length">How many of the first 64 bytes of the OS/2 table the font has.</param>
/// <param name="Weight">The weight the OS/2 table gives, as it is; 0 for a font without one.</param>
/// <param name="Width">The width class the OS/2 table gives, as it is; 0 for a font without one.</param>
/// <param name="StyleFlags">The style flags of the OS/2 table; 0 for a font without them.</param>
internal sealed record FontStructure(
    bool Cff, Dictionary<string, (long Offset, long Length)> Tables, int UnitsPerEm, int MacStyle, bool LongGlyphIndex,
    int NumHMetrics, int NumGlyphs, int Os2Length, int Weight, int Width, int StyleFlags);

/// <summary>
/// Reads from a font file what a <see cref="PdfFontCollection"/> needs to register it: the names and the style of
/// each font in it. It also checks the tables that are read when the font is used (the character map, the
/// glyph index, the kerning and the character identifiers of a CID-keyed font), so that a font that is registered can be loaded later. It does not read the
/// outlines of the glyphs, which are most of a file, so a folder of fonts can be registered without loading
/// them.
/// </summary>
/// <remarks>
/// <para>
/// It refuses a file for the reasons <see cref="TrueTypeFontFace"/> refuses one when it loads it, and by the
/// same code: <see cref="ReadStructure"/>, <see cref="ReadNames"/>, <see cref="CharacterMap"/>,
/// <see cref="GlyphIndex"/>, <see cref="CidCharset"/> and <see cref="KerningData"/> are what both go by.
/// </para>
/// <para>
/// What it costs to read a font is bounded, whatever the file says: the limits below cap what is read and
/// what is made of it. A file that goes beyond a limit that a real font never reaches is refused with the
/// limit in the message; nothing is cut off without a word.
/// </para>
/// <para>
/// Every read is checked against the length of what is read from, and a read that fails the check throws
/// <see cref="PdfNotSupportedException"/>. No other kind of exception is caught and passed off as a damaged
/// file: one that got out of here would be a fault in this code, and should be seen as one.
/// </para>
/// </remarks>
internal static class FontFileReader
{
    /// <summary>
    /// A collection file may not claim more fonts than this; one that does is refused. The largest ones in use
    /// hold a few hundred.
    /// </summary>
    internal const int MostFontsInAFile = 4096;
    /// <summary>A font may not claim more tables than this; one that does is refused. Fonts have a few dozen.</summary>
    internal const int MostTablesInAFont = 256;
    /// <summary>
    /// How many records of a font's name table are looked at, from the first. Fonts have a few hundred at most.
    /// Records after these are passed over, so a name they hold is not found; the font is not refused for it.
    /// </summary>
    internal const int MostNameRecordsLookedAt = 4096;
    /// <summary>
    /// The longest name that is read, in bytes: 256 characters in the two-byte encoding nearly every name is
    /// in. A font whose family, style, full or PostScript name is longer is refused: that is not a name.
    /// </summary>
    internal const int MostBytesInAName = 512;
    /// <summary>How much of a name table is read in one piece. The records that are looked at fit in it, and in most fonts every name does.</summary>
    private const int NameTableReadAtOnce = 1 << 16;
    /// <summary>A table up to this size is read into a buffer that is used again for the next one; a larger one gets a buffer of its own.</summary>
    private const int LargestPooledTable = 1 << 20;

    /// <summary>The fonts of a file: one, or every font of a collection.</summary>
    /// <param name="data">The bytes of the file.</param>
    /// <param name="checkTables">
    /// True to check the character map, the glyph index, the kerning and the character identifiers of every font as well,
    /// as registering does. False to read the names only, for a caller that loads the font next: loading makes the same checks.
    /// </param>
    /// <exception cref="PdfNotSupportedException">The bytes are not a font that NuxPdf can use. The message is the reason.</exception>
    public static List<FontDescription> Describe(FontBytes data, bool checkTables = true)
    {
        // A font is loaded into one array, and an array has a longest length.
        if (data.Length > Array.MaxLength)
            throw new PdfNotSupportedException($"It is {FontTable.Number(data.Length)} bytes long. A font file of more than {FontTable.Number(Array.MaxLength)} bytes cannot be loaded.");
        long count = FontsOfCollection(data);
        var fonts = new List<FontDescription>();
        if (count < 0)
        {
            fonts.Add(DescribeFont(data, 0, 0, collection: false, listsSeen: null, checkTables ? new TableChecks(data, null) : null)!);
            return fonts;
        }
        byte[] offsets = ArrayPool<byte>.Shared.Rent((int)(4 * count));
        try
        {
            data.Read(12, offsets.AsSpan(0, (int)(4 * count)));
            // An entry that points at a list of tables which an entry before it pointed at is that font again,
            // and is passed over: a file cannot have the same font read once for each of its entries. So is an
            // entry with a list of its own that names the same tables at the same places.
            var seen = new HashSet<uint>();
            var listsSeen = new HashSet<ulong>();
            // The fonts of a collection share tables. A table that was checked for one font is not checked
            // again for the next, so a file cannot have one table read once for each of its fonts either.
            var checks = checkTables ? new TableChecks(data, new Dictionary<(string, long, long, int), bool>()) : null;
            for (int i = 0; i < count; i++)
            {
                uint directory = U32(offsets.AsSpan(4 * i));
                if (!seen.Add(directory)) continue;
                try
                {
                    if (DescribeFont(data, directory, i, collection: true, listsSeen, checks) is { } font) fonts.Add(font);
                }
                catch (PdfNotSupportedException e) { throw new PdfNotSupportedException($"Font {i + 1} of the {count} in the collection: {e.Message}", e); }
            }
            return fonts;
        }
        finally { ArrayPool<byte>.Shared.Return(offsets); }
    }

    /// <summary>
    /// How many fonts a collection file says it holds, after its list of fonts has been checked; -1 for a file
    /// that is not a collection. The place of font <c>i</c> in the file is the four-byte number at <c>12 + 4 * i</c>.
    /// </summary>
    /// <exception cref="PdfNotSupportedException">The file is too short to be a font, or its list of fonts is damaged or beyond the limit.</exception>
    internal static long FontsOfCollection(FontBytes data)
    {
        if (data.Length == 0) throw new PdfNotSupportedException("It is empty.");
        if (data.Length < 12) throw new PdfNotSupportedException("Not a font file.");
        Span<byte> start = stackalloc byte[12];
        data.Read(0, start);
        if (U32(start) != 0x74746366) return -1; // 'ttcf'
        long count = U32(start[8..]);
        if (count == 0 || 12 + 4 * count > data.Length) throw new PdfNotSupportedException("The font collection's list of fonts is damaged.");
        if (count > MostFontsInAFile) throw new PdfNotSupportedException($"The font collection claims to hold {count} fonts; at most {MostFontsInAFile} are read.");
        return count;
    }

    /// <summary>
    /// The header tables of one font, checked: its list of tables, the tables every font must have, and the
    /// numbers in them that everything else is read by.
    /// </summary>
    /// <param name="data">The bytes of the file.</param>
    /// <param name="directory">Where the font's list of tables starts.</param>
    /// <param name="collection">Whether the file is a collection.</param>
    /// <param name="fingerprint">Takes in what is read; see <see cref="FontDescription"/>.</param>
    /// <param name="listsSeen">The lists of tables of the fonts of a collection that were read before this one, or null.</param>
    /// <returns>Null for a font of a collection whose list of tables is in <paramref name="listsSeen"/> already.</returns>
    /// <exception cref="PdfNotSupportedException">The font cannot be used. The message is the reason.</exception>
    internal static FontStructure? ReadStructure(FontBytes data, long directory, bool collection, ref ulong fingerprint, HashSet<ulong>? listsSeen)
    {
        Span<byte> header = stackalloc byte[12];
        data.Read(directory, header);
        uint format = U32(header);
        bool cff = format == 0x4F54544F; // 'OTTO'
        if (!cff && format != 0x00010000 && format != 0x74727565)
            throw new PdfNotSupportedException(format is 0x774F4646 or 0x774F4632   // 'wOFF', 'wOF2'
                ? "It is a WOFF file, a font packed for web pages. Use the font's TrueType or OpenType file (.ttf, .otf or .ttc)."
                : "Unrecognized font format.");
        if (cff && collection) throw new PdfNotSupportedException("Collections of CFF-flavoured OpenType fonts are not supported; use a single .otf file.");

        var tables = ReadDirectory(data, directory + 12, U16(header[4..]), ref fingerprint, U32(header), listsSeen);
        if (tables is null) return null;
        if (cff && !tables.ContainsKey("CFF ") && tables.ContainsKey("CFF2"))
            throw new PdfNotSupportedException("It holds all weights of the font in one file with PostScript outlines (CFF2), which NuxPdf does not read. Use the font's TrueType file (.ttf), with all weights or with one, or its .otf file for one weight, such as Regular.");
        string[] needed = cff ? ["head", "hhea", "maxp", "hmtx", "cmap", "CFF "] : ["head", "hhea", "maxp", "hmtx", "cmap", "loca", "glyf"];
        foreach (string required in needed)
            if (!tables.ContainsKey(required)) throw new PdfNotSupportedException($"Font is missing the required '{required}' table.");
        if (tables["head"].Length < 54 || tables["hhea"].Length < 36 || tables["maxp"].Length < 6) throw new PdfNotSupportedException("The font's header tables are truncated.");

        Span<byte> head = stackalloc byte[54], hhea = stackalloc byte[36], maxp = stackalloc byte[6];
        data.Read(tables["head"].Offset, head);
        data.Read(tables["hhea"].Offset, hhea);
        data.Read(tables["maxp"].Offset, maxp);
        // Not the checksum of the whole file at 8: it differs between a font in a file of its own and in a collection.
        fingerprint = Mix(Mix(fingerprint, head[..8]), head[12..]);
        int unitsPerEm = U16(head[18..]), macStyle = U16(head[44..]), locaFormat = (short)U16(head[50..]);
        int numHMetrics = U16(hhea[34..]), numGlyphs = U16(maxp[4..]);
        if (unitsPerEm < 16 || numHMetrics < 1 || tables["hmtx"].Length < numHMetrics * 4) throw new PdfNotSupportedException("The font's metrics are damaged.");
        if (!cff && locaFormat is not (0 or 1))
            throw new PdfNotSupportedException($"The font's header gives {locaFormat} as the format of its glyph index. The formats are 0 and 1.");
        if (!cff && tables["loca"].Length < (numGlyphs + 1) * (locaFormat == 0 ? 2 : 4)) throw new PdfNotSupportedException("The font's glyph index is truncated.");

        // The OS/2 table: weight at 4, width at 6, embedding permissions at 8, style flags at 62.
        Span<byte> os2 = stackalloc byte[64];
        int os2Length = 0;
        if (tables.TryGetValue("OS/2", out var os2Table))
        {
            os2Length = (int)Math.Min(os2Table.Length, os2.Length);
            data.Read(os2Table.Offset, os2[..os2Length]);
            fingerprint = Mix(fingerprint, os2[..os2Length]);
        }
        if (os2Length >= 10 && (U16(os2[8..]) & 0x000F) == 0x0002) throw new PdfNotSupportedException("This font's license flags do not permit embedding.");
        CheckCharacterMaps(data, tables["cmap"]);
        return new FontStructure(cff, tables, unitsPerEm, macStyle, locaFormat == 1, numHMetrics, numGlyphs, os2Length,
            Weight: os2Length >= 6 ? U16(os2[4..]) : 0, Width: os2Length >= 8 ? U16(os2[6..]) : 0, StyleFlags: os2Length >= 64 ? U16(os2[62..]) : 0);
    }

    /// <summary>
    /// What a font says about itself. Null for a font of a collection file whose list of tables is one that
    /// <paramref name="listsSeen"/> has already: the same tables at the same places are the same font, and it
    /// is not read a second time.
    /// </summary>
    private static FontDescription? DescribeFont(FontBytes data, long directory, int index, bool collection, HashSet<ulong>? listsSeen, TableChecks? checks)
    {
        ulong fingerprint = FingerprintStart;
        if (ReadStructure(data, directory, collection, ref fingerprint, listsSeen) is not { } font) return null;
        var tables = font.Tables;
        int macStyle = font.MacStyle, os2Length = font.Os2Length;

        int styleFlags = font.StyleFlags;
        bool italic = (styleFlags & 0x0201) != 0 || (macStyle & 0x02) != 0;   // italic or oblique
        bool markedBold = (styleFlags & 0x0020) != 0 || (macStyle & 0x01) != 0;
        int weight = font.Weight;
        if (weight is >= 1 and <= 9) weight *= 100;   // some old fonts count 1 to 9
        if (weight < 1 || weight > 1000) weight = markedBold ? 700 : 400;
        else if (markedBold && weight < 700) weight = 700;
        // Not where only the names are read: what is in the file is loaded next.
        int bold = 0;
        if (checks?.Weights(font) is { } weights) (weight, bold) = weights;
        int width = os2Length >= 8 ? font.Width : 5;
        if (width < 1 || width > 9) width = 5;

        var names = tables.TryGetValue("name", out var nameTable) ? ReadNames(data, nameTable, ref fingerprint) : new Names();
        string? typographicFamily = names.Best(16);
        string family = typographicFamily ?? names.Best(1) ?? names.Best(4) ?? names.Best(6)
            ?? throw new PdfNotSupportedException("The font does not say what its family name is, so it cannot be asked for by name.");
        string ordinaryFamily = names.Best(1) ?? family;
        string ordinaryStyle = names.Best(2) ?? (markedBold, italic) switch
        {
            (true, true) => "Bold Italic", (true, false) => "Bold", (false, true) => "Italic", _ => "Regular",
        };

        // The style within the family. A font that gives a typographic family and no typographic style leaves it
        // to be worked out: "Regular" of the ordinary family "Q Light" is "Light" of the family "Q".
        string style;
        bool styleIsKnown = true;
        if (names.Best(17) is { } typographicStyle) style = typographicStyle;
        else if (typographicFamily is null || string.Equals(family, ordinaryFamily, StringComparison.OrdinalIgnoreCase)) style = ordinaryStyle;
        else if (ordinaryFamily.Length > family.Length && ordinaryFamily.StartsWith(family, StringComparison.OrdinalIgnoreCase)
            && ordinaryFamily[family.Length] is ' ' or '-')
        {
            string rest = ordinaryFamily[(family.Length + 1)..].Trim();
            bool plain = ordinaryStyle.Equals("Regular", StringComparison.OrdinalIgnoreCase) || ordinaryStyle.Equals("Roman", StringComparison.OrdinalIgnoreCase)
                || ordinaryStyle.Equals("Normal", StringComparison.OrdinalIgnoreCase);
            style = rest.Length == 0 ? ordinaryStyle : plain ? rest : rest + " " + ordinaryStyle;
        }
        else (style, styleIsKnown) = (ordinaryStyle, false);   // the two family names have nothing in common
        string fullName = names.Best(4) ?? (styleIsKnown ? family + " " + style : ordinaryFamily + " " + ordinaryStyle);

        // The names of this one face. Family and style together name it too, where the style is the font's own
        // word for it. Many fonts give their regular face the family's name as its full name: that is the name
        // of the family, under which the family is found, and not a name of the one face.
        var faceNames = new List<string>(4);
        void NameOfTheFace(string? name)
        {
            if (name is null || faceNames.Contains(name, StringComparer.OrdinalIgnoreCase)) return;
            if (name.Equals(family, StringComparison.OrdinalIgnoreCase) || name.Equals(ordinaryFamily, StringComparison.OrdinalIgnoreCase)) return;
            faceNames.Add(name);
        }
        NameOfTheFace(names.Best(4));
        NameOfTheFace(names.Best(6));
        if (styleIsKnown) NameOfTheFace(family + " " + style);
        NameOfTheFace(ordinaryFamily + " " + ordinaryStyle);
        if (faceNames.Count == 0) faceNames.Add(fullName);   // a font that has no name but its family's
        // Last, because it reads the most: what is wrong with a file is mostly found before this.
        checks?.Check(font);
        return new FontDescription(index, family, ordinaryFamily, style, ordinaryStyle, fullName, faceNames, weight, width, italic, fingerprint, bold);
    }

    /// <summary>
    /// The tables of a font by tag. Every table has to lie inside the file. Null when the list, with the format
    /// of the font, is one that <paramref name="listsSeen"/> has already; otherwise the list is added to it.
    /// </summary>
    private static Dictionary<string, (long Offset, long Length)>? ReadDirectory(FontBytes data, long position, int numTables, ref ulong fingerprint, uint format, HashSet<ulong>? listsSeen)
    {
        if (numTables > MostTablesInAFont) throw new PdfNotSupportedException($"It claims to have {numTables} tables. A font of more than {MostTablesInAFont} tables is not read.");
        if (position + 16L * numTables > data.Length) throw new PdfNotSupportedException("The font's list of tables is cut short.");
        byte[] records = ArrayPool<byte>.Shared.Rent(Math.Max(16, 16 * numTables));
        try
        {
            data.Read(position, records.AsSpan(0, 16 * numTables));
            if (listsSeen is not null)
            {
                // Tags, checksums, places and lengths: everything that the rest of the description is read by.
                Span<byte> start = stackalloc byte[6];
                BinaryPrimitives.WriteUInt32BigEndian(start, format);
                BinaryPrimitives.WriteUInt16BigEndian(start[4..], (ushort)numTables);
                if (!listsSeen.Add(Mix(Mix(FingerprintStart, start), records.AsSpan(0, 16 * numTables)))) return null;
            }
            var tables = new Dictionary<string, (long, long)>(numTables, StringComparer.Ordinal);
            for (int i = 0; i < numTables; i++)
            {
                var record = records.AsSpan(i * 16, 16);
                string tag = Encoding.ASCII.GetString(record[..4]);
                long offset = U32(record[8..]), length = U32(record[12..]);
                if (offset + length > data.Length) throw new PdfNotSupportedException($"The font's '{FontTable.Shown(record[..4])}' table lies outside the file.");
                // The tag, the checksum and the length of the table. Not where it lies: that differs from file to file.
                fingerprint = Mix(Mix(fingerprint, record[..8]), record[12..]);
                tables[tag] = (offset, length);
            }
            return tables;
        }
        finally { ArrayPool<byte>.Shared.Return(records); }
    }

    /// <summary>
    /// Refuses a font without a character map that <see cref="TrueTypeFontFace"/> can use. Only the list of maps
    /// is read, and a font with an unusually long list is given the benefit of the doubt: loading it decides.
    /// </summary>
    private static void CheckCharacterMaps(FontBytes data, (long Offset, long Length) cmap)
    {
        const int mostMapsLookedAt = 32;
        // Nothing is read outside the table. The messages are the ones the full check of the table gives
        // (CharacterMap.Read), which is made when the font is loaded and when its tables are checked.
        PdfNotSupportedException CutShort(long at) => FontTable.CutShort("cmap", at, cmap.Length);
        if (cmap.Length < 4) throw CutShort(2);
        Span<byte> header = stackalloc byte[4];
        data.Read(cmap.Offset, header);
        int count = U16(header[2..]);
        if (count > (cmap.Length - 4) / 8)
            throw new PdfNotSupportedException($"The font's 'cmap' table is damaged: it claims {FontTable.Number(count)} character maps of 8 bytes each at byte 4, and it is {FontTable.Number(cmap.Length)} bytes long.");
        if (count > mostMapsLookedAt) return;
        Span<byte> records = stackalloc byte[8 * mostMapsLookedAt];
        records = records[..(8 * count)];
        data.Read(cmap.Offset + 4, records);
        Span<byte> format = stackalloc byte[2];
        var unread = new List<(int, int, int)>();
        for (int i = 0; i < count; i++)
        {
            var record = records.Slice(i * 8, 8);
            long map = U32(record[4..]);
            if (map > cmap.Length - 2) throw CutShort(map);
            data.Read(cmap.Offset + map, format);
            var kind = (U16(record), U16(record[2..]), U16(format));
            if (CharacterMap.Score(kind.Item1, kind.Item2, kind.Item3) >= 0) return;
            unread.Add(kind);
        }
        throw CharacterMap.NoneToUse(unread);
    }

    /// <summary>A check of one table. It is given the bytes of the table and the font the table belongs to.</summary>
    private delegate bool TableCheck(ReadOnlySpan<byte> table, FontStructure font);

    /// <summary>
    /// Checks, for the fonts of one file, the tables that are read when a font is used: the character map, the
    /// glyph index, the kerning and the character identifiers. The checks are the ones <see cref="TrueTypeFontFace"/> makes when it loads
    /// the font, by the same code, so a font that passes here loads.
    /// </summary>
    /// <param name="data">The bytes of the file.</param>
    /// <param name="done">
    /// For a collection: the tables that were checked for a font before, and what came of it. The fonts of a
    /// collection share tables, and a table is checked once. Null for a file of one font.
    /// </param>
    private sealed class TableChecks(FontBytes data, Dictionary<(string Tag, long Offset, long Length, int Variant), bool>? done)
    {
        // What the checks of one file may read. The four tables of one font cannot be more than four times the
        // file. The fonts of a collection could each name a different piece of the same bytes as a table, and
        // the file would be read once for each of its fonts; that is where this runs out.
        private long _bytesLeft = 4 * data.Length;

        /// <exception cref="PdfNotSupportedException">A table is damaged. The message is the reason.</exception>
        public void Check(FontStructure font)
        {
            Run("cmap", font.Tables["cmap"], 0, font, static (table, f) =>
            {
                CharacterMap.Read(table, 0, table.Length, f.NumGlyphs, keep: false);
                return true;
            });
            if (!font.Cff)
            {
                // ReadStructure has checked that the table is this long at least. What lies after is not read.
                int entry = font.LongGlyphIndex ? 4 : 2;
                Run("loca", (font.Tables["loca"].Offset, (font.NumGlyphs + 1L) * entry), entry, font, static (table, f) =>
                {
                    GlyphIndex.Check(table, f.NumGlyphs, f.LongGlyphIndex);
                    return true;
                });
            }
            // Only the charset is read, a few pieces of the table: most of it is outlines.
            else CidCharset.Read(data, font.Tables["CFF "], font.NumGlyphs);
            // The kern table is read for a font whose GPOS table has no kerning, and for no other.
            bool kerned = font.Tables.TryGetValue("GPOS", out var gpos) && Run("GPOS", gpos, 0, font, static (table, _) => KerningData.CheckGpos(table));
            if (!kerned && font.Tables.TryGetValue("kern", out var kern))
                Run("kern", kern, 0, font, static (table, _) =>
                {
                    KerningData.CheckKern(table);
                    return true;
                });
        }

        // The fonts of a collection with the same tables have the same weights.
        private readonly Dictionary<string, (int, int)?> _weights = new();
        private long _bytesLeftForWeights = 4 * data.Length;

        /// <summary>
        /// The regular and the bold weight of a font with all weights in one file (0 for no bold), read and checked as when the font is
        /// loaded (<see cref="FontVariations.Read"/>). Null for any other font, and for one whose weights cannot be read: that one is
        /// loaded in the weight its outlines are stored in, with a warning in the document.
        /// </summary>
        public (int Regular, int Bold)? Weights(FontStructure font)
        {
            if (font.Cff || !font.Tables.ContainsKey("fvar")) return null;
            // The tables that are read whole, and of the largest, gvar, the front.
            var pieces = FontVariations.Tables.Where(font.Tables.ContainsKey).Select(tag => (Tag: tag, font.Tables[tag].Offset, font.Tables[tag].Length)).ToList();
            long gvarLength = 0, all = pieces.Sum(piece => piece.Length);
            var key = new StringBuilder().Append(font.NumGlyphs);
            if (font.Tables.TryGetValue("gvar", out var gvar)) gvarLength = gvar.Length;
            foreach (var piece in pieces) key.Append(' ').Append(piece.Tag).Append(piece.Offset).Append('+').Append(piece.Length);
            key.Append(' ').Append(gvar.Offset).Append('+').Append(gvar.Length);
            if (_weights.TryGetValue(key.ToString(), out var known)) return known;
            (int, int)? found = null;
            try
            {
                if (gvarLength >= 20)
                {
                    Span<byte> header = stackalloc byte[20];
                    data.Read(gvar.Offset, header);
                    pieces.Add(("gvar", gvar.Offset, Math.Min(gvarLength, FontVariations.FrontOfGvar(header))));
                }
                // Tables that lie on top of one another are refused when the font is loaded.
                if (all + gvarLength <= data.Length)
                {
                    long read = pieces.Sum(piece => piece.Length);
                    if ((_bytesLeftForWeights -= read) < 0)
                        throw new PdfNotSupportedException($"Its fonts lay their tables on top of one another: checking them would read more than four times the {FontTable.Number(data.Length)} bytes of the file.");
                    var bytes = new byte[read];
                    var tables = new Dictionary<string, (int Offset, int Length)>();
                    int at = 0;
                    foreach (var (tag, offset, length) in pieces)
                    {
                        data.Read(offset, bytes.AsSpan(at, (int)length));
                        tables[tag] = (at, (int)length);
                        at += (int)length;
                    }
                    if (FontVariations.Read(bytes, tables, font.NumGlyphs, bold: false, data.Length, gvarLength) is { } drawn)
                        found = (Math.Clamp((int)drawn.Weight, 1, 1000), Math.Clamp((int)(drawn.Bold ?? 0), 0, 1000));
                }
            }
            catch (PdfNotSupportedException) { }
            return _weights[key.ToString()] = found;
        }

        private bool Run(string tag, (long Offset, long Length) table, int variant, FontStructure font, TableCheck check)
        {
            var key = (tag, table.Offset, table.Length, variant);
            if (done is not null && done.TryGetValue(key, out bool known)) return known;
            _bytesLeft -= table.Length;
            if (_bytesLeft < 0)
                throw new PdfNotSupportedException($"Its fonts lay their tables on top of one another: checking them would read more than four times the {FontTable.Number(data.Length)} bytes of the file.");

            // The table lies inside the file, and the file is no longer than an array can be.
            int length = (int)table.Length;
            bool result;
            if (data.TryGet(table.Offset, length, out var inMemory)) result = check(inMemory, font);
            else
            {
                bool pooled = length <= LargestPooledTable;
                byte[] buffer = pooled ? ArrayPool<byte>.Shared.Rent(length) : new byte[length];
                try
                {
                    data.Read(table.Offset, buffer.AsSpan(0, length));
                    result = check(buffer.AsSpan(0, length), font);
                }
                finally
                {
                    if (pooled) ArrayPool<byte>.Shared.Return(buffer);
                }
            }
            if (done is not null) done[key] = result;
            return result;
        }
    }

    /// <summary>The names of a font that are read: one spelling of each kind.</summary>
    internal sealed class Names
    {
        /// <summary>1 and 2: ordinary family and style. 4: full name. 6: PostScript name. 16 and 17: typographic family and style.</summary>
        public static readonly int[] Ids = [1, 2, 4, 6, 16, 17];
        private readonly string?[] _texts = new string?[Ids.Length];

        public static int Slot(int id) => id switch { 1 => 0, 2 => 1, 4 => 2, 6 => 3, 16 => 4, 17 => 5, _ => -1 };

        public static string What(int id) => id switch
        {
            1 => "family name", 2 => "style name", 4 => "full name", 6 => "PostScript name", 16 => "typographic family name", _ => "typographic style name",
        };

        public void Set(int slot, string text) => _texts[slot] = text;

        /// <summary>The spelling to show: the English one a Windows program would show, or the nearest to it. Null when the font has none.</summary>
        public string? Best(int id) => _texts[Slot(id)];
    }

    /// <summary>
    /// Reads the names of a font: those a collection lists it under, and those it is embedded under. A name table is a list of records, each saying which name it is, in
    /// which language, and where its bytes are; nothing in the format stops the records from being many, long,
    /// or all the same bytes. So the record to read for each kind of name is chosen from the records alone, and
    /// only the chosen one is turned into text: six short texts at most, whatever the table says.
    /// </summary>
    internal static Names ReadNames(FontBytes data, (long Offset, long Length) table, ref ulong fingerprint)
    {
        var names = new Names();
        if (table.Length < 6) return names;
        int size = (int)Math.Min(table.Length, NameTableReadAtOnce);
        byte[] rented = ArrayPool<byte>.Shared.Rent(size);
        try
        {
            var bytes = rented.AsSpan(0, size);
            data.Read(table.Offset, bytes);
            fingerprint = Mix(fingerprint, bytes[..6]);
            int count = Math.Min((int)U16(bytes[2..]), MostNameRecordsLookedAt), strings = U16(bytes[4..]);

            // For each kind of name, the record that is preferred; of two that are preferred alike, the first.
            Span<int> chosen = stackalloc int[Names.Ids.Length], rank = stackalloc int[Names.Ids.Length];
            chosen.Fill(-1);
            rank.Fill(-1);
            for (int i = 0; i < count; i++)
            {
                int at = 6 + i * 12;
                if (at + 12 > size) break;
                var record = bytes.Slice(at, 12);
                int slot = Names.Slot(U16(record[6..]));
                if (slot < 0) continue;
                int platform = U16(record), encoding = U16(record[2..]), length = U16(record[8..]);
                // A record that is empty, that cannot be read as text, or that lies outside the table is no name.
                if (length == 0 || !CanDecode(platform, encoding) || strings + U16(record[10..]) + length > table.Length) continue;
                int preferred = Rank(platform, encoding, U16(record[4..]));
                if (preferred > rank[slot]) (chosen[slot], rank[slot]) = (i, preferred);
            }

            Span<byte> beyond = stackalloc byte[MostBytesInAName];
            for (int slot = 0; slot < chosen.Length; slot++)
            {
                if (chosen[slot] < 0) continue;
                var record = bytes.Slice(6 + chosen[slot] * 12, 12);
                int length = U16(record[8..]), offset = strings + U16(record[10..]);
                if (length > MostBytesInAName)
                    throw new PdfNotSupportedException($"Its {Names.What(Names.Ids[slot])} (name {Names.Ids[slot]}) is {length} bytes long. A font name of more than {MostBytesInAName} bytes is not read.");
                // The bytes of the name: in what was read at the start, or read now.
                scoped ReadOnlySpan<byte> raw;
                if (offset + length <= size) raw = bytes.Slice(offset, length);
                else
                {
                    data.Read(table.Offset + offset, beyond[..length]);
                    raw = beyond[..length];
                }
                fingerprint = Mix(Mix(fingerprint, record[..10]), raw);
                string text = Decode(U16(record), U16(record[2..]), raw);
                // Control characters do not belong in a name; some fonts pad their names with zero bytes.
                text = string.Concat(text.Where(c => c >= ' ')).Trim();
                if (text.Length > 0) names.Set(slot, text);
            }
            return names;
        }
        finally { ArrayPool<byte>.Shared.Return(rented); }
    }

    /// <summary>How much a spelling is preferred: US English for Windows first, names in other languages last.</summary>
    private static int Rank(int platform, int encoding, int language) => platform switch
    {
        3 when language == 0x0409 => 5,
        3 when (language & 0x03FF) == 0x09 => 4,   // English of another country
        0 => 3,
        1 when encoding == 0 && language == 0 => 2,   // English for the Macintosh
        3 => 1,
        _ => 0,
    };

    /// <summary>Whether a name for this platform is text that can be read: Unicode, Windows, or the Macintosh in the Roman script.</summary>
    private static bool CanDecode(int platform, int encoding) => platform is 0 or 3 || (platform == 1 && encoding == 0);

    private static string Decode(int platform, int encoding, ReadOnlySpan<byte> bytes)
    {
        if (platform != 1)   // Unicode and Windows: UTF-16, high byte first
            return Encoding.BigEndianUnicode.GetString(bytes[..(bytes.Length & ~1)]);
        var text = new StringBuilder(bytes.Length);   // Macintosh, Roman script
        foreach (byte b in bytes) text.Append(b < 0x80 ? (char)b : MacRoman[b - 0x80]);
        return text.ToString();
    }

    /// <summary>The characters of the bytes 0x80 to 0xFF in the Macintosh Roman character set.</summary>
    private const string MacRoman =
        "ÄÅÇÉÑÖÜáàâäãåçéè" +
        "êëíìîïñóòôöõúùûü" +
        "†°¢£§•¶ß®©™´¨≠ÆØ" +
        "∞±≤≥¥µ∂∑∏π∫ªºΩæø" +
        "¿¡¬√ƒ≈∆«»… ÀÃÕŒœ" +
        "–—“”‘’÷◊ÿŸ⁄€‹›ﬁﬂ" +
        "‡·‚„‰ÂÊÁËÈÍÎÏÌÓÔ" +
        "ÒÚÛÙıˆ˜¯˘˙˚¸˝˛ˇ";

    // Another in every process: fingerprints are only compared within one, and two fonts cannot simply be made to have the same.
    private static readonly ulong FingerprintStart = BitConverter.ToUInt64(System.Security.Cryptography.RandomNumberGenerator.GetBytes(8));

    /// <summary>Takes bytes into a fingerprint (the FNV-1a hash, 64 bits).</summary>
    private static ulong Mix(ulong fingerprint, ReadOnlySpan<byte> bytes)
    {
        foreach (byte b in bytes) fingerprint = (fingerprint ^ b) * 0x100000001B3;
        return fingerprint;
    }

    private static ushort U16(ReadOnlySpan<byte> bytes) => BinaryPrimitives.ReadUInt16BigEndian(bytes);
    private static uint U32(ReadOnlySpan<byte> bytes) => BinaryPrimitives.ReadUInt32BigEndian(bytes);
}
