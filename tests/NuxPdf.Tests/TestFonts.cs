using System.Buffers.Binary;
using System.Text;
using NuxPdf.Fonts;

/// <summary>
/// Font files for tests, made from the built-in ones: the same glyphs under another name, weight and style. So
/// a family with a Light and a Black face can be tested without adding a font file to the repository.
/// </summary>
internal static class TestFonts
{
    /// <summary>The bytes of a built-in font file, such as "Arimo-Bold".</summary>
    public static byte[] BuiltIn(string name) => BundledFontFiles.Read(name);

    /// <summary>
    /// A copy of a font file that says other things about itself. It gets a name table of its own, with one
    /// US English name of each kind, and its weight, width and style flags are overwritten.
    /// </summary>
    /// <param name="font">A TrueType file with an OS/2 table.</param>
    /// <param name="family">The ordinary family name (name 1).</param>
    /// <param name="style">The ordinary style (name 2): Regular, Bold, Italic or Bold Italic in a well-made font.</param>
    /// <param name="weight">100 to 900.</param>
    /// <param name="italic">Whether the font marks itself as italic.</param>
    /// <param name="width">1 to 9; 5 is normal, 3 condensed.</param>
    /// <param name="typographicFamily">The typographic family name (name 16); null for a font without one.</param>
    /// <param name="typographicStyle">The typographic style (name 17); null for a font without one.</param>
    /// <param name="markedBold">Whether the font marks itself as bold; when null, it does if <paramref name="style"/> says Bold.</param>
    /// <param name="fullName">The full name (name 4); when null, family and style together.</param>
    /// <param name="embeddingForbidden">True to set the licence flags that forbid embedding.</param>
    /// <param name="postScriptName">The PostScript name (name 6), which a loaded face gives as its name; when null, family and style with a hyphen.</param>
    public static byte[] Renamed(byte[] font, string family, string style, int weight = 400, bool italic = false, int width = 5,
        string? typographicFamily = null, string? typographicStyle = null, bool? markedBold = null, string? fullName = null, bool embeddingForbidden = false,
        string? postScriptName = null)
    {
        string wholeFamily = typographicFamily ?? family, wholeStyle = typographicStyle ?? style;
        var names = new List<(int Id, string Text)>
        {
            (1, family), (2, style), (4, fullName ?? wholeFamily + " " + wholeStyle),
            (6, postScriptName ?? wholeFamily.Replace(" ", "") + "-" + wholeStyle.Replace(" ", "")),
        };
        if (typographicFamily is not null) names.Add((16, typographicFamily));
        if (typographicStyle is not null) names.Add((17, typographicStyle));

        // The name table: a header, a record for each name, then the texts.
        var texts = new MemoryStream();
        var table = new byte[6 + 12 * names.Count];
        BinaryPrimitives.WriteUInt16BigEndian(table.AsSpan(2), (ushort)names.Count);
        BinaryPrimitives.WriteUInt16BigEndian(table.AsSpan(4), (ushort)table.Length);
        for (int i = 0; i < names.Count; i++)
        {
            byte[] text = Encoding.BigEndianUnicode.GetBytes(names[i].Text);
            var record = table.AsSpan(6 + 12 * i, 12);
            BinaryPrimitives.WriteUInt16BigEndian(record, 3);             // Windows
            BinaryPrimitives.WriteUInt16BigEndian(record[2..], 1);        // Unicode
            BinaryPrimitives.WriteUInt16BigEndian(record[4..], 0x0409);   // US English
            BinaryPrimitives.WriteUInt16BigEndian(record[6..], (ushort)names[i].Id);
            BinaryPrimitives.WriteUInt16BigEndian(record[8..], (ushort)text.Length);
            BinaryPrimitives.WriteUInt16BigEndian(record[10..], (ushort)texts.Length);
            texts.Write(text);
        }

        // The new table goes after everything else, and the font's list of tables is pointed at it.
        int at = (font.Length + 3) & ~3;
        var renamed = new byte[at + table.Length + (int)texts.Length];
        font.CopyTo(renamed, 0);
        table.CopyTo(renamed, at);
        texts.ToArray().CopyTo(renamed, at + table.Length);
        int nameRecord = TableRecord(renamed, "name");
        BinaryPrimitives.WriteUInt32BigEndian(renamed.AsSpan(nameRecord + 8), (uint)at);
        BinaryPrimitives.WriteUInt32BigEndian(renamed.AsSpan(nameRecord + 12), (uint)(renamed.Length - at));

        bool bold = markedBold ?? style.Contains("Bold", StringComparison.Ordinal);
        int os2 = (int)BinaryPrimitives.ReadUInt32BigEndian(renamed.AsSpan(TableRecord(renamed, "OS/2") + 8));
        BinaryPrimitives.WriteUInt16BigEndian(renamed.AsSpan(os2 + 4), (ushort)weight);
        BinaryPrimitives.WriteUInt16BigEndian(renamed.AsSpan(os2 + 6), (ushort)width);
        if (embeddingForbidden) BinaryPrimitives.WriteUInt16BigEndian(renamed.AsSpan(os2 + 8), 0x0002);
        // Style flags: 0x01 italic, 0x20 bold, 0x40 regular. The other bits stay as they are.
        int flags = BinaryPrimitives.ReadUInt16BigEndian(renamed.AsSpan(os2 + 62)) & ~0x61;
        flags |= (italic ? 0x01 : 0) | (bold ? 0x20 : 0) | (!italic && !bold ? 0x40 : 0);
        BinaryPrimitives.WriteUInt16BigEndian(renamed.AsSpan(os2 + 62), (ushort)flags);
        int head = (int)BinaryPrimitives.ReadUInt32BigEndian(renamed.AsSpan(TableRecord(renamed, "head") + 8));
        BinaryPrimitives.WriteUInt16BigEndian(renamed.AsSpan(head + 44), (ushort)((bold ? 1 : 0) | (italic ? 2 : 0)));
        return renamed;
    }

    /// <summary>
    /// One font of a collection file as a file of its own: the same tables, byte for byte, laid out anew.
    /// </summary>
    public static byte[] OutOfCollection(byte[] collection, int index)
    {
        int directory = (int)BinaryPrimitives.ReadUInt32BigEndian(collection.AsSpan(12 + 4 * index));
        int count = BinaryPrimitives.ReadUInt16BigEndian(collection.AsSpan(directory + 4));
        var file = new MemoryStream();
        file.Write(collection, directory, 12 + 16 * count);
        var records = new byte[16 * count];
        for (int i = 0; i < count; i++)
        {
            var record = collection.AsSpan(directory + 12 + 16 * i, 16);
            int offset = (int)BinaryPrimitives.ReadUInt32BigEndian(record[8..]), length = (int)BinaryPrimitives.ReadUInt32BigEndian(record[12..]);
            record.CopyTo(records.AsSpan(16 * i));
            BinaryPrimitives.WriteUInt32BigEndian(records.AsSpan(16 * i + 8), (uint)file.Length);
            file.Write(collection, offset, length);
            while (file.Length % 4 != 0) file.WriteByte(0);
        }
        byte[] font = file.ToArray();
        records.CopyTo(font, 12);
        return font;
    }

    /// <summary>
    /// A font file of a few thousand bytes, for tests that need many fonts: the first font of the collection
    /// in tests/assets, which holds a handful of characters.
    /// </summary>
    public static byte[] Small() => OutOfCollection(File.ReadAllBytes(TestSupport.Asset("DejaVuSubset.ttc")), 0);

    /// <summary>
    /// A copy of a font that has the given characters and no others, under another name: each of them looks like one of the
    /// letters from "A" on. So a text in Japanese can be tested without a font file for it.
    /// </summary>
    /// <param name="font">A TrueType file with an OS/2 table.</param>
    /// <param name="family">The name of the family. The PostScript name is the same without spaces.</param>
    /// <param name="characters">The characters; those outside the basic plane too.</param>
    /// <param name="style">Regular or Bold.</param>
    public static byte[] WithCharacters(byte[] font, string family, string characters, string style = "Regular")
    {
        var letters = (NuxPdf.Fonts.TrueTypeFontFace)NuxPdf.PdfFontFace.FromBytes(font);
        var all = characters.EnumerateRunes().Select(rune => rune.Value).Distinct().Order().ToArray();
        // A character map in format 12, for Windows and all of Unicode: one group for each character.
        var map = new byte[12 + 16 + 12 * all.Length];
        BinaryPrimitives.WriteUInt16BigEndian(map.AsSpan(2), 1);
        BinaryPrimitives.WriteUInt16BigEndian(map.AsSpan(4), 3);
        BinaryPrimitives.WriteUInt16BigEndian(map.AsSpan(6), 10);
        BinaryPrimitives.WriteUInt32BigEndian(map.AsSpan(8), 12);
        BinaryPrimitives.WriteUInt16BigEndian(map.AsSpan(12), 12);
        BinaryPrimitives.WriteUInt32BigEndian(map.AsSpan(16), (uint)(map.Length - 12));
        BinaryPrimitives.WriteUInt32BigEndian(map.AsSpan(24), (uint)all.Length);
        for (int i = 0; i < all.Length; i++)
        {
            BinaryPrimitives.WriteUInt32BigEndian(map.AsSpan(28 + 12 * i), (uint)all[i]);
            BinaryPrimitives.WriteUInt32BigEndian(map.AsSpan(32 + 12 * i), (uint)all[i]);
            BinaryPrimitives.WriteUInt32BigEndian(map.AsSpan(36 + 12 * i), (uint)letters.GlyphFor(all[i] < 0x7F ? all[i] : 'A' + i % 26));
        }
        int at = (font.Length + 3) & ~3;
        var copy = new byte[at + map.Length];
        font.CopyTo(copy, 0);
        map.CopyTo(copy, at);
        int record = TableRecord(copy, "cmap");
        BinaryPrimitives.WriteUInt32BigEndian(copy.AsSpan(record + 8), (uint)at);
        BinaryPrimitives.WriteUInt32BigEndian(copy.AsSpan(record + 12), (uint)map.Length);
        return Renamed(copy, family, style, weight: style == "Bold" ? 700 : 400, postScriptName: family.Replace(" ", "") + "-" + style);
    }

    /// <summary>
    /// A font of <see cref="WithCharacters"/> in which some of the characters have an empty glyph, as a font has that draws them in
    /// layers of color. <paramref name="table"/> is the name of a table for color, or null for a font without one.
    /// </summary>
    public static byte[] WithEmptyGlyphs(byte[] font, string family, string characters, string empty, string? table)
    {
        var made = WithCharacters(font, family, characters);
        int space = ((NuxPdf.Fonts.TrueTypeFontFace)NuxPdf.PdfFontFace.FromBytes(font)).GlyphFor(' ');
        var map = made.AsSpan((int)BinaryPrimitives.ReadUInt32BigEndian(made.AsSpan(TableRecord(made, "cmap") + 8)) + 28);
        for (; map.Length >= 12 && BinaryPrimitives.ReadUInt32BigEndian(map) is > 0 and <= 0x10FFFF and var c; map = map[12..])
            if (empty.Contains(char.ConvertFromUtf32((int)c), StringComparison.Ordinal)) BinaryPrimitives.WriteUInt32BigEndian(map[8..], (uint)space);
        // The table that this one takes the place of says something about the glyphs that nothing here asks.
        if (table is not null) Encoding.ASCII.GetBytes(table).CopyTo(made, TableRecord(made, "FFTM"));
        return made;
    }

    /// <summary>One record of a name table: which name it is, and where its bytes are among the texts.</summary>
    public readonly record struct NameRecord(int Platform, int Encoding, int Language, int Id, int Length, int Offset)
    {
        /// <summary>A name for Windows in US English, which is the spelling that is preferred.</summary>
        public static NameRecord Windows(int id, int length, int offset) => new(3, 1, 0x0409, id, length, offset);
        /// <summary>A name for the Macintosh in English, one byte for each character.</summary>
        public static NameRecord Macintosh(int id, int length, int offset) => new(1, 0, 0, id, length, offset);
    }

    /// <summary>
    /// A copy of a font with a name table made of the given records, as they are: nothing checks that they make
    /// sense. Nothing in the format stops records from sharing their bytes, or from pointing into the records.
    /// </summary>
    /// <param name="font">A TrueType file.</param>
    /// <param name="records">The records, in this order.</param>
    /// <param name="texts">The bytes the records point into.</param>
    /// <param name="textsAt">Where the table says its texts start; when null, after the records, where <paramref name="texts"/> are put.</param>
    /// <param name="size">The length of the table, when it is to be longer than its records and texts.</param>
    public static byte[] WithNameRecords(byte[] font, IReadOnlyList<NameRecord> records, byte[] texts, int? textsAt = null, int size = 0)
    {
        int after = 6 + 12 * records.Count;
        var table = new byte[Math.Max(size, after + texts.Length)];
        BinaryPrimitives.WriteUInt16BigEndian(table.AsSpan(2), (ushort)records.Count);
        BinaryPrimitives.WriteUInt16BigEndian(table.AsSpan(4), (ushort)(textsAt ?? after));
        for (int i = 0; i < records.Count; i++)
        {
            var record = table.AsSpan(6 + 12 * i, 12);
            BinaryPrimitives.WriteUInt16BigEndian(record, (ushort)records[i].Platform);
            BinaryPrimitives.WriteUInt16BigEndian(record[2..], (ushort)records[i].Encoding);
            BinaryPrimitives.WriteUInt16BigEndian(record[4..], (ushort)records[i].Language);
            BinaryPrimitives.WriteUInt16BigEndian(record[6..], (ushort)records[i].Id);
            BinaryPrimitives.WriteUInt16BigEndian(record[8..], (ushort)records[i].Length);
            BinaryPrimitives.WriteUInt16BigEndian(record[10..], (ushort)records[i].Offset);
        }
        texts.CopyTo(table, after);

        int at = (font.Length + 3) & ~3;
        var copy = new byte[at + table.Length];
        font.CopyTo(copy, 0);
        table.CopyTo(copy, at);
        int nameRecord = TableRecord(copy, "name");
        BinaryPrimitives.WriteUInt32BigEndian(copy.AsSpan(nameRecord + 8), (uint)at);
        BinaryPrimitives.WriteUInt32BigEndian(copy.AsSpan(nameRecord + 12), (uint)table.Length);
        return copy;
    }

    /// <summary>
    /// A collection file whose every entry is the one font. All entries point at one list of tables, or each at
    /// a list of its own; the lists name the same tables.
    /// </summary>
    /// <param name="font">A TrueType file that holds one font.</param>
    /// <param name="entries">How many fonts the collection says it holds.</param>
    /// <param name="aListForEach">True to give every entry a list of tables of its own.</param>
    public static byte[] CollectionOfOneFont(byte[] font, int entries, bool aListForEach = false)
    {
        int listLength = 12 + 16 * BinaryPrimitives.ReadUInt16BigEndian(font.AsSpan(4));
        int lists = aListForEach ? entries : 1, listsAt = 12 + 4 * entries;
        int fontAt = (listsAt + lists * listLength + 3) & ~3;
        var file = new byte[fontAt + font.Length];
        "ttcf"u8.CopyTo(file);
        BinaryPrimitives.WriteUInt32BigEndian(file.AsSpan(4), 0x00010000);
        BinaryPrimitives.WriteUInt32BigEndian(file.AsSpan(8), (uint)entries);
        font.CopyTo(file, fontAt);
        // A list of tables for the font where it lies now: every table is further on by the place of the font.
        byte[] list = font[..listLength];
        for (int record = 12; record < listLength; record += 16)
            BinaryPrimitives.WriteUInt32BigEndian(list.AsSpan(record + 8), BinaryPrimitives.ReadUInt32BigEndian(list.AsSpan(record + 8)) + (uint)fontAt);
        for (int i = 0; i < lists; i++) list.CopyTo(file, listsAt + i * listLength);
        for (int i = 0; i < entries; i++)
            BinaryPrimitives.WriteUInt32BigEndian(file.AsSpan(12 + 4 * i), (uint)(listsAt + (aListForEach ? i : 0) * listLength));
        return file;
    }

    /// <summary>Where a table's entry in the font's list of tables starts: tag, checksum, offset, length.</summary>
    private static int TableRecord(byte[] font, string tag)
    {
        int count = BinaryPrimitives.ReadUInt16BigEndian(font.AsSpan(4));
        for (int i = 0; i < count; i++)
            if (Encoding.ASCII.GetString(font, 12 + 16 * i, 4) == tag) return 12 + 16 * i;
        throw new InvalidOperationException($"The font has no '{tag}' table.");
    }

    /// <summary>
    /// "Quill Sans": Arimo's four files under another family name, named as a family of four is named.
    /// File name to bytes.
    /// </summary>
    public static Dictionary<string, byte[]> QuillSans() => new()
    {
        ["QuillSans-Regular.ttf"] = Renamed(BuiltIn("Arimo-Regular"), "Quill Sans", "Regular"),
        ["QuillSans-Bold.ttf"] = Renamed(BuiltIn("Arimo-Bold"), "Quill Sans", "Bold", 700),
        ["QuillSans-Italic.ttf"] = Renamed(BuiltIn("Arimo-Italic"), "Quill Sans", "Italic", italic: true),
        ["QuillSans-BoldItalic.ttf"] = Renamed(BuiltIn("Arimo-BoldItalic"), "Quill Sans", "Bold Italic", 700, italic: true),
    };

    /// <summary>
    /// "Quill Serif": a family of fourteen faces made from Tinos's four files, named the way large families
    /// are. The four of the family itself have the ordinary names; every other face has an ordinary family
    /// of its own ("Quill Serif Light") and says in its typographic names that it belongs to "Quill Serif".
    /// File name to bytes.
    /// </summary>
    public static Dictionary<string, byte[]> QuillSerif()
    {
        byte[] regular = BuiltIn("Tinos-Regular"), bold = BuiltIn("Tinos-Bold"), italic = BuiltIn("Tinos-Italic"), boldItalic = BuiltIn("Tinos-BoldItalic");
        byte[] Other(byte[] font, string style, int weight, bool slanted = false, int width = 5)
        {
            // "Light Italic" is the italic face of the ordinary family "Quill Serif Light".
            string upright = style.Replace(" Italic", "");
            return Renamed(font, "Quill Serif " + upright, slanted ? "Italic" : "Regular", weight, slanted, width, "Quill Serif", style);
        }
        return new()
        {
            ["QuillSerif-Regular.ttf"] = Renamed(regular, "Quill Serif", "Regular"),
            ["QuillSerif-Bold.ttf"] = Renamed(bold, "Quill Serif", "Bold", 700),
            ["QuillSerif-Italic.ttf"] = Renamed(italic, "Quill Serif", "Italic", italic: true),
            ["QuillSerif-BoldItalic.ttf"] = Renamed(boldItalic, "Quill Serif", "Bold Italic", 700, italic: true),
            ["QuillSerif-Thin.ttf"] = Other(regular, "Thin", 100),
            ["QuillSerif-Light.ttf"] = Other(regular, "Light", 300),
            ["QuillSerif-LightItalic.ttf"] = Other(italic, "Light Italic", 300, slanted: true),
            ["QuillSerif-Medium.ttf"] = Other(regular, "Medium", 500),
            ["QuillSerif-SemiBold.ttf"] = Other(bold, "SemiBold", 600),
            ["QuillSerif-ExtraBold.ttf"] = Other(bold, "ExtraBold", 800),
            ["QuillSerif-Black.ttf"] = Other(bold, "Black", 900),
            ["QuillSerif-BlackItalic.ttf"] = Other(boldItalic, "Black Italic", 900, slanted: true),
            ["QuillSerif-Condensed.ttf"] = Other(regular, "Condensed", 400, width: 3),
            ["QuillSerif-CondensedBold.ttf"] = Renamed(bold, "Quill Serif Condensed", "Bold", 700, width: 3, typographicFamily: "Quill Serif", typographicStyle: "Condensed Bold"),
        };
    }

    /// <summary>A folder of its own under the system's temporary folder, deleted with everything in it at the end.</summary>
    public sealed class Folder : IDisposable
    {
        public string Path { get; } = Directory.CreateTempSubdirectory("nuxpdf-fonts-").FullName;

        /// <summary>Writes the files into the folder, or into a folder inside it, and returns that folder.</summary>
        public string Write(IReadOnlyDictionary<string, byte[]> files, string? inside = null)
        {
            string folder = inside is null ? Path : System.IO.Path.Combine(Path, inside);
            Directory.CreateDirectory(folder);
            foreach (var (name, bytes) in files) File.WriteAllBytes(System.IO.Path.Combine(folder, name), bytes);
            return folder;
        }

        public string PathOf(string name) => System.IO.Path.Combine(Path, name);

        public void Dispose()
        {
            try { Directory.Delete(Path, recursive: true); }
            catch (Exception e) when (e is IOException or UnauthorizedAccessException) { }
        }
    }
}
