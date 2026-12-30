using System.Buffers.Binary;
using System.Text;

/// <summary>
/// "Rod Sans": a font with all its weights in one file, made here of a few hundred bytes, whose results can be worked out by
/// hand. Its weights go from 100, in which its outlines are stored, to 900.
/// </summary>
/// <remarks>
/// <para>Weight 400 is 300/800 = 0.375 of the way, which its table avar makes 0.5. Weight 700 is 0.75 of the way, which avar makes 0.8.
/// So a change of 100 at the weight 900 is 50 in regular and 80 in bold.</para>
/// <list type="table">
/// <item><term>A</term><description>An upright bar from x = 100 to 200, 700 high, 300 wide. At 900 its right edge and its width are 200 more. Only two of its four points are named; the others follow from them.</description></item>
/// <item><term>V</term><description>The same bar. At 900 nothing changes, but halfway its top is 100 higher: 100 in regular, and (1 - 0.8) / 0.5 of it, 40, in bold.</description></item>
/// <item><term>Á</term><description>An A, and a V that is 50 to the right, and at 900 40 more.</description></item>
/// </list>
/// </remarks>
internal static class VariableFont
{
    public const int Space = 1, A = 2, V = 3, Composite = 4, Glyphs = 5;

    private sealed class Writer
    {
        private readonly List<byte> _all = new();
        public Writer U8(params ReadOnlySpan<int> numbers) { foreach (int n in numbers) _all.Add((byte)n); return this; }
        public Writer U16(params ReadOnlySpan<int> numbers) { foreach (int n in numbers) U8(n >> 8, n); return this; }
        public Writer U32(params ReadOnlySpan<long> numbers) { foreach (long n in numbers) U16((int)(n >> 16), (int)n); return this; }
        public Writer Tag(string tag) { _all.AddRange(Encoding.ASCII.GetBytes(tag)); return this; }
        public Writer Add(params ReadOnlySpan<byte> bytes) { _all.AddRange(bytes); return this; }
        public Writer Even() { if (_all.Count % 2 != 0) U8(0); return this; }
        public int Length => _all.Count;
        public byte[] Made => _all.ToArray();
    }

    /// <summary>A share of an axis or of a weight as the font writes it: 1 is 0x4000.</summary>
    private static int Share(double value) => (int)Math.Round(value * 16384);
    private static long Fixed(double value) => (long)Math.Round(value * 65536);

    /// <summary>The tables of the font. A test changes some and puts them together with <see cref="File"/>.</summary>
    /// <param name="ascii">Whether every sign of ASCII that the font lacks looks like its A, so that a text can be written in it.</param>
    /// <param name="least">The lightest weight.</param>
    /// <param name="stored">The weight the outlines are stored in.</param>
    /// <param name="most">The boldest weight.</param>
    /// <param name="family">The name of the family.</param>
    /// <param name="italic">Whether the font says that it is italic.</param>
    /// <param name="names">Whether the font has names for its regular and its bold weight.</param>
    public static Dictionary<string, byte[]> Tables(bool ascii = false, double least = 100, double stored = 100, double most = 900, string family = "Rod Sans", bool italic = false, bool names = true)
    {
        var all = new Dictionary<string, byte[]>
        {
            ["head"] = new Writer().U16(1, 0).U32(0x10000, 0, 0x5F0F3CF5).U16(0, 1000).U32(0, 0, 0, 0).U16(100, 0, 200, 700).U16(italic ? 2 : 0, 8, 2, 0, 0).Made,
            ["hhea"] = new Writer().U16(1, 0, 800, -200, 0, 300, 0, 0, 0, 1, 0, 0, 0, 0, 0, 0, 0, Glyphs).Made,
            ["maxp"] = new Writer().U16(1, 0, Glyphs, 4, 1, 8, 2, 2, 0, 1, 1, 0, 64, 0, 2, 1).Made,
            ["hmtx"] = new Writer().U16(500, 0, 250, 0, 300, 100, 300, 100, 300, 100).Made,
            // Instructions for the stored outlines, which do nothing here.
            ["cvt "] = [0, 0], ["fpgm"] = [0x4F], ["prep"] = [0x4F],
            ["post"] = new Writer().U32(0x30000, 0).U16(0, 0).U32(0, 0, 0, 0, 0).Made,
        };
        var os2 = new Writer().U16(4, 300, 100, 5, 0).Add(new byte[52]).U16(italic ? 1 : 0x40, 32, 0xFFFF, 800, -200, 0, 800, 200).U32(0, 0).U16(500, 700, 0, 32, 2);
        all["OS/2"] = os2.Made;

        // The characters: one group for each.
        var map = new SortedDictionary<int, int> { [' '] = Space, ['A'] = A, ['V'] = V, [0xC1] = Composite };
        if (ascii) for (int c = '!'; c <= '~'; c++) map.TryAdd(c, A);
        var cmap = new Writer().U16(0, 1, 3, 10).U32(12).U16(12, 0).U32(16 + 12 * map.Count, 0, map.Count);
        foreach (var (c, glyph) in map) cmap.U32(c, c, glyph);
        all["cmap"] = cmap.Made;

        // The bar: four points, clockwise from the lower left, each with its two steps in words, and an instruction (0x4F, which does nothing here).
        byte[] bar = new Writer().U16(1, 100, 0, 200, 700, 3, 1).U8(0x4F, 1, 1, 1, 1).U16(100, 0, 100, 0).U16(0, 700, 0, -700).Even().Made;
        // Two parts, placed in bytes: "more parts follow" is 0x20, "these are places" 2.
        byte[] both = new Writer().U16(-1, 100, 0, 250, 700).U16(0x22, A).U8(0, 0).U16(2, V).U8(50, 0).Made;
        Parts(all, "loca", "glyf", [[], [], bar, bar, both]);

        all["fvar"] = new Writer().U16(1, 0, 16, 2, 1, 20, 2, 10).Tag("wght").U32(Fixed(least), Fixed(stored), Fixed(most)).U16(0, 300)
            .U16(301, 0).U32(Fixed(400)).U16(303).U16(302, 0).U32(Fixed(700)).U16(304).Made;
        all["avar"] = new Writer().U16(1, 0, 0, 1, 5).U16(Share(-1), Share(-1), 0, 0, Share(0.375), Share(0.5), Share(0.75), Share(0.8), Share(1), Share(1)).Made;

        // What changes of each glyph. The width goes by the second of four points after those of the outline.
        // A: the points 0, 2 and 5 are named, in bytes: x is 0, 200 and 200 more, in words, and y does not change.
        byte[] a = Changes([(0xA000, [Share(1)], new Writer().U8(3, 2, 0, 2, 3).U8(0x42).U16(0, 200, 200).U8(0x82).Made)]);
        // V: a shared place, halfway between the start and the end; every point is named (0). Only y of the points 1 and 2 changes.
        byte[] v = Changes([(0x6000, [0, Share(1)], new Writer().U8(0).U8(0x87).U8(0x80, 1, 100, 100, 0x84).Made)]);
        byte[] c1 = Changes([(0xA000, [Share(1)], new Writer().U8(0).U8(0x80, 0, 40, 0x80, 0x40).U16(200).U8(0x81).U8(0x85).Made)]);
        // A space has no outline, and its width is 60 more.
        byte[] space = Changes([(0xA000, [Share(1)], new Writer().U8(0).U8(0x80, 0, 60, 0x81).U8(0x83).Made)]);
        all["gvar"] = Gvar(1, [Share(0.5)], [[], space, a, v, c1]);

        // One set of changes, each in a column for the end of the axis.
        all["HVAR"] = new Writer().U16(1, 0).U32(20, 0, 0, 0).Add(Store([0], [60], [200], [0], [200])).Made;
        var records = new Writer();
        foreach (var (tag, row) in new[] { ("cpht", 0), ("hasc", 1), ("hdsc", 2) }) records.Tag(tag).U16(0, row);
        all["MVAR"] = new Writer().U16(1, 0, 0, 8, 3, 12 + records.Length).Add(records.Made).Add(Store([20], [100], [-50])).Made;
        all["GDEF"] = new Writer().U16(1, 3, 0, 0, 0, 0, 0).U32(18).Add(Store([-100])).Made;
        // Kerning: 50 less between A and V, and what the store of GDEF has for the place 0, 0 on top of it. The place is counted from the set of pairs.
        // The coverage of the first glyph is at 12, the set of its one pair at 18, and what the weight changes 8 bytes further.
        byte[] kern = new Writer().U16(1, 12, 0x44, 0, 1, 18).U16(1, 1, A).U16(1, V, -50, 8).U16(0, 0, 0x8000).Made;
        all["GPOS"] = new Writer().U16(1, 0, 10, 30, 44).U16(1).Tag("DFLT").U16(8, 4, 0, 0, 0xFFFF, 1, 0).U16(1).Tag("kern").U16(8, 0, 1, 0).U16(1, 4, 2, 0, 1, 8).Add(kern).Made;

        string plain = family.Replace(" ", "");
        var named = new List<(int Id, string Text)> { (1, family + " Thin"), (2, italic ? "Italic" : "Regular"), (4, family + (italic ? " Thin Italic" : " Thin")), (6, plain + (italic ? "-ThinItalic" : "-Thin")), (16, family), (17, italic ? "Thin Italic" : "Thin") };
        if (names) named.AddRange([(303, plain + (italic ? "-Italic" : "-Regular")), (304, plain + (italic ? "-BoldItalic" : "-Bold"))]);
        Writer name = new Writer().U16(0, named.Count, 6 + 12 * named.Count), texts = new();
        foreach (var (id, text) in named) { name.U16(3, 1, 0x409, id, 2 * text.Length, texts.Length); texts.Add(Encoding.BigEndianUnicode.GetBytes(text)); }
        all["name"] = name.Add(texts.Made).Made;
        return all;
    }

    /// <summary>What changes of one glyph: the sets of changes, each with its flags, the places it names and its bytes.</summary>
    public static byte[] Changes((int Flags, int[] Places, byte[] Data)[] sets)
    {
        var header = new Writer().U16(sets.Length, 0);
        var data = new Writer();
        foreach (var (flags, places, bytes) in sets) { header.U16(bytes.Length, flags).U16(places); data.Add(bytes); }
        int dataAt = header.Length;
        byte[] all = header.Add(data.Made).Even().Made;
        BinaryPrimitives.WriteUInt16BigEndian(all.AsSpan(2), (ushort)dataAt);
        return all;
    }

    /// <summary>A table gvar with the shared places and the changes of each glyph.</summary>
    public static byte[] Gvar(int axes, int[] shared, IReadOnlyList<byte[]> glyphs)
    {
        int sharedAt = 20 + 4 * (glyphs.Count + 1), dataAt = sharedAt + 2 * shared.Length;
        var table = new Writer().U16(1, 0, axes, shared.Length / axes).U32(sharedAt).U16(glyphs.Count, 1).U32(dataAt);
        int at = 0;
        table.U32(0);
        foreach (byte[] glyph in glyphs) table.U32(at += glyph.Length);
        table.U16(shared);
        foreach (byte[] glyph in glyphs) table.Add(glyph);
        return table.Made;
    }

    /// <summary>A store of changes with one region, whose changes are whole at the end of the axis: a row of one number for each place.</summary>
    private static byte[] Store(params int[][] rows)
    {
        var store = new Writer().U16(1).U32(12).U16(1).U32(22).U16(1, 1, 0, Share(1), Share(1)).U16(rows.Length, 1, 1, 0);
        foreach (int[] row in rows) store.U16(row);
        return store.Made;
    }

    /// <summary>A table of pieces, one after the other, and the table that says where each is, in four bytes.</summary>
    public static void Parts(Dictionary<string, byte[]> tables, string index, string data, IReadOnlyList<byte[]> pieces)
    {
        Writer places = new Writer().U32(0), all = new();
        foreach (byte[] piece in pieces) { all.Add(piece); places.U32(all.Length); }
        (tables[index], tables[data]) = (places.Made, all.Made);
        BinaryPrimitives.WriteUInt16BigEndian(tables["head"].AsSpan(50), 1);
    }

    /// <summary>The tables as a font file.</summary>
    public static byte[] File(Dictionary<string, byte[]> tables, uint format = 0x00010000)
    {
        var list = new Writer().U32(format).U16(tables.Count, 0, 0, 0);
        var data = new Writer();
        foreach (var (tag, table) in tables.OrderBy(one => one.Key, StringComparer.Ordinal))
        {
            uint sum = 0;
            for (int i = 0; i < table.Length; i++) sum += (uint)table[i] << 8 * (3 - i % 4);
            list.Tag(tag).U32(sum, 12 + 16 * tables.Count + data.Length, table.Length);
            data.Add(table);
            while (data.Length % 4 != 0) data.U8(0);
        }
        return list.Add(data.Made).Made;
    }

    /// <summary>The font with one table changed, or without it where the change gives null.</summary>
    public static byte[] With(string tag, Func<byte[], byte[]?> change)
    {
        var tables = Tables();
        if (change((byte[])tables[tag].Clone()) is { } changed) tables[tag] = changed;
        else tables.Remove(tag);
        return File(tables);
    }
}
