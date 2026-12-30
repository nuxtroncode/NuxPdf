using System.Buffers.Binary;
using System.Text;
using NuxPdf.IO;
using NuxPdf.Objects;

namespace NuxPdf.Fonts;

/// <summary>
/// A TrueType font file whose glyph index was checked: a font as it was loaded, or one that NuxPdf embedded. The outlines that are <c>added</c> to it have the numbers after
/// those of its own, all with one width, and are no parts of others: the font of the file has a width for each glyph then (NUXPDF-298).
/// </summary>
internal readonly struct FontProgram(byte[] data, IReadOnlyDictionary<string, (int Offset, int Length)> tables, int glyphs, bool longIndex, IReadOnlyList<byte[]>? added = null, int addedWidth = 0)
{
    // The tables of an embedded font, and those of them that it cannot do without.
    private static readonly string[] Needed = ["head", "loca", "glyf", "hhea", "maxp", "hmtx"], Instructions = ["cvt ", "fpgm", "prep"];

    /// <summary>A font that NuxPdf embedded, or null for a file that is not as <see cref="Subset(IEnumerable{int}, byte[])"/> writes one.</summary>
    public static FontProgram? Embedded(byte[] data)
    {
        var d = data.AsSpan();
        if (d.Length < 12 || BinaryPrimitives.ReadUInt32BigEndian(d) != 0x00010000) return null;
        int n = BinaryPrimitives.ReadUInt16BigEndian(d[4..]);
        if (d.Length < 12 + n * 16) return null;
        var tables = new Dictionary<string, (int Offset, int Length)>();
        for (int at = 12; at < 12 + n * 16; at += 16)
        {
            string tag = Encoding.ASCII.GetString(d.Slice(at, 4));
            uint offset = BinaryPrimitives.ReadUInt32BigEndian(d[(at + 8)..]), length = BinaryPrimitives.ReadUInt32BigEndian(d[(at + 12)..]);
            if ((long)offset + length > d.Length || !(Needed.Contains(tag) || Instructions.Contains(tag)) || !tables.TryAdd(tag, ((int)offset, (int)length))) return null;
        }
        if (!Needed.All(tables.ContainsKey) || tables["head"].Length < 54 || tables["maxp"].Length < 6) return null;
        if (BinaryPrimitives.ReadInt16BigEndian(d[(tables["head"].Offset + 50)..]) != 1) return null;
        int glyphs = BinaryPrimitives.ReadUInt16BigEndian(d[(tables["maxp"].Offset + 4)..]);
        var (index, bytes) = tables["loca"];
        if (bytes != (glyphs + 1) * 4) return null;
        try { GlyphIndex.Check(d.Slice(index, bytes), glyphs, longFormat: true); }
        catch (PdfNotSupportedException) { return null; }
        if (BinaryPrimitives.ReadUInt32BigEndian(d[(index + glyphs * 4)..]) > tables["glyf"].Length) return null;
        return new FontProgram(data, tables, glyphs, longIndex: true);
    }

    private ushort U16(int o) => BinaryPrimitives.ReadUInt16BigEndian(data.AsSpan(o));
    private short S16(int o) => BinaryPrimitives.ReadInt16BigEndian(data.AsSpan(o));
    private uint U32(int o) => BinaryPrimitives.ReadUInt32BigEndian(data.AsSpan(o));

    public (int Offset, int Length) GlyphLocation(int gid)
    {
        int loca = tables["loca"].Offset, glyf = tables["glyf"].Offset;
        long a, b;
        if (!longIndex) { a = U16(loca + gid * 2) * 2L; b = U16(loca + gid * 2 + 2) * 2L; }
        else { a = U32(loca + gid * 4); b = U32(loca + gid * 4 + 4); }
        // The glyphs follow one another, as was checked. One that would end outside the file is taken to be empty.
        if (b <= a || glyf + b > data.Length) return (0, 0);
        return ((int)(glyf + a), (int)(b - a));
    }

    /// <summary>The left side bearing of a glyph, from the table hmtx.</summary>
    public int Bearing(int gid)
    {
        int metrics = U16(tables["hhea"].Offset + 34);
        long at = gid < metrics ? gid * 4L + 2 : metrics * 4L + (gid - metrics) * 2L;
        // The last bearings are missing in some fonts.
        return at + 2 <= tables["hmtx"].Length ? S16(tables["hmtx"].Offset + (int)at) : 0;
    }

    /// <summary>Builds a font program that keeps glyph ids but only carries outlines for the given glyphs.</summary>
    /// <remarks>
    /// A glyph can be put together from other glyphs, and those from others. Each glyph is followed once,
    /// however often and by whatever it is named, so glyphs that name each other in a circle end the walk
    /// like any others. The glyphs do not share bytes (whoever made this has checked the glyph index), so the
    /// walk reads no more than the outlines are long, and the subset is no longer than they are.
    /// </remarks>
    public byte[] Subset(IEnumerable<int> usedGlyphs, byte[]? cmap = null) => Subset(usedGlyphs, cmap, null, null, out _);

    /// <summary>The same with the outlines of another weight than the one they are stored in.</summary>
    /// <param name="usedGlyphs">The glyphs.</param>
    /// <param name="cmap">A character map for the subset, or null for none.</param>
    /// <param name="weight">Makes the outlines, or null for those that are stored.</param>
    /// <param name="advance">The width of a glyph at that weight.</param>
    /// <param name="box">What all glyphs lie in: what the font says, made larger where a glyph of the weight needs it.</param>
    /// <param name="second">Glyphs that are in it a second time, as each stands for two characters (NUXPDF-311): the number each has there, which is after those of
    /// all others, and the glyph, which is one of those used. Null or empty for none.</param>
    public byte[] Subset(IEnumerable<int> usedGlyphs, byte[]? cmap, FontVariations.Run? weight, Func<int, int>? advance, out (int XMin, int YMin, int XMax, int YMax) box,
        IReadOnlyDictionary<int, int>? second = null)
    {
        var keep = new SortedSet<int> { 0 };
        var todo = new Stack<int>(usedGlyphs);
        // The font is made longer only where one of those is used, so that every other file stays as it was.
        int own = glyphs, all = added is not null && todo.Any(g => g >= own) ? own + added.Count : own;
        foreach (int g in todo) if (g >= own && g < all) keep.Add(g);
        if (second is { Count: > 0 })
        {
            all = second.Keys.Max() + 1;
            keep.UnionWith(second.Keys);
        }
        // Glyph 0, which is drawn for a character the font does not have, is always kept. Its parts are
        // followed when it is used, and like those of every glyph only once.
        bool followedGlyph0 = false;
        while (todo.Count > 0)
        {
            int g = todo.Pop();
            if (g < 0 || g >= glyphs) continue;
            if (g == 0)
            {
                if (followedGlyph0) continue;
                followedGlyph0 = true;
            }
            else if (!keep.Add(g)) continue;
            var (off, len) = GlyphLocation(g);
            if (len < 10 || S16(off) >= 0) continue;
            int p = off + 10; // composite glyph: follow its components
            while (p + 4 <= off + len)
            {
                int flags = U16(p);
                todo.Push(U16(p + 2));
                p += 4 + ((flags & 1) != 0 ? 4 : 2);
                if ((flags & 8) != 0) p += 2; else if ((flags & 0x40) != 0) p += 4; else if ((flags & 0x80) != 0) p += 8;
                if ((flags & 0x20) == 0) break;
            }
        }

        using var glyf = new MemoryStream();
        var loca = new byte[(all + 1) * 4];
        // At another weight than the stored one every glyph has a width of its own, and only those that are kept have one here.
        var hmtx = weight is null ? [] : new byte[all * 4];
        int header = tables["head"].Offset;
        box = (S16(header + 36), S16(header + 38), S16(header + 40), S16(header + 42));
        for (int at = 0; at < all; at++)
        {
            BinaryPrimitives.WriteUInt32BigEndian(loca.AsSpan(at * 4), (uint)glyf.Length);
            if (!keep.Contains(at)) continue;
            int g = InFont(at);
            // Only the built-in Cousine has some, and that has no other weights.
            if (g >= own)
            {
                glyf.Write(added![g - own]);
                while (glyf.Length % 4 != 0) glyf.WriteByte(0);
                continue;
            }
            var (off, len) = GlyphLocation(g);
            // The width first: a glyph whose width is not read at the weight stays as it is stored.
            if (weight is not null) BinaryPrimitives.WriteUInt16BigEndian(hmtx.AsSpan(at * 4), (ushort)advance!(g));
            if (weight?.Glyph(g, this) is { } varied)
            {
                glyf.Write(varied.Bytes);
                BinaryPrimitives.WriteInt16BigEndian(hmtx.AsSpan(at * 4 + 2), (short)varied.Bearing);
                if (varied.Bytes.Length > 0) box = (Math.Min(box.XMin, varied.Box.XMin), Math.Min(box.YMin, varied.Box.YMin), Math.Max(box.XMax, varied.Box.XMax), Math.Max(box.YMax, varied.Box.YMax));
            }
            else
            {
                if (weight is null) glyf.Write(data, off, len);
                else glyf.Write(WithoutInstructions(data.AsSpan(off, len)));
                if (weight is not null) BinaryPrimitives.WriteInt16BigEndian(hmtx.AsSpan(at * 4 + 2), (short)Bearing(g));
            }
            while (glyf.Length % 4 != 0) glyf.WriteByte(0);
        }
        BinaryPrimitives.WriteUInt32BigEndian(loca.AsSpan(all * 4), (uint)glyf.Length);

        var head = data.AsSpan(tables["head"].Offset, tables["head"].Length).ToArray();
        BinaryPrimitives.WriteUInt32BigEndian(head.AsSpan(8), 0);  // checkSumAdjustment, patched below
        BinaryPrimitives.WriteInt16BigEndian(head.AsSpan(50), 1);  // long loca offsets

        var kept = new SortedDictionary<string, byte[]>(StringComparer.Ordinal)
        {
            ["head"] = head, ["loca"] = loca, ["glyf"] = glyf.ToArray(),
        };
        foreach (var tag in new[] { "hhea", "maxp", "hmtx", "cvt ", "fpgm", "prep" })
            if (tables.TryGetValue(tag, out var t)) kept[tag] = data.AsSpan(t.Offset, t.Length).ToArray();

        if (all > own)
        {
            BinaryPrimitives.WriteUInt16BigEndian(kept["maxp"].AsSpan(4), (ushort)all);
            BinaryPrimitives.WriteUInt16BigEndian(kept["hhea"].AsSpan(34), (ushort)all);
            var widths = new byte[all * 4];
            int metrics = U16(tables["hhea"].Offset + 34);
            for (int at = 0; at < all; at++)
            {
                int g = InFont(at);
                var one = widths.AsSpan(at * 4, 4);
                if (g < own)
                {
                    BinaryPrimitives.WriteUInt16BigEndian(one, U16(tables["hmtx"].Offset + Math.Min(g, metrics - 1) * 4));
                    BinaryPrimitives.WriteInt16BigEndian(one[2..], (short)Bearing(g));
                }
                // The width, and where the outline begins, which is its own left edge. The numbers after those are of no glyph, but for the second ones.
                else if (added is not null && g - own < added.Count) (one[0], one[1], one[2], one[3]) = ((byte)(addedWidth >> 8), (byte)addedWidth, added[g - own][2], added[g - own][3]);
            }
            kept["hmtx"] = widths;
        }
        if (weight is not null)
        {
            BinaryPrimitives.WriteInt16BigEndian(head.AsSpan(36), (short)box.XMin);
            BinaryPrimitives.WriteInt16BigEndian(head.AsSpan(38), (short)box.YMin);
            BinaryPrimitives.WriteInt16BigEndian(head.AsSpan(40), (short)box.XMax);
            BinaryPrimitives.WriteInt16BigEndian(head.AsSpan(42), (short)box.YMax);
            kept["hmtx"] = hmtx;
            BinaryPrimitives.WriteUInt16BigEndian(kept["hhea"].AsSpan(34), (ushort)all);
            // The instructions and their values are for the stored outlines.
            foreach (string tag in Instructions) kept.Remove(tag);
        }
        if (cmap is not null) kept["cmap"] = cmap;
        int n = kept.Count;
        int pow = 1, log = 0;
        while (pow * 2 <= n) { pow *= 2; log++; }
        int headerLen = 12 + n * 16;
        int total = headerLen + kept.Values.Sum(t => (t.Length + 3) & ~3);
        var font = new byte[total];
        var span = font.AsSpan();
        BinaryPrimitives.WriteUInt32BigEndian(span, 0x00010000);
        BinaryPrimitives.WriteUInt16BigEndian(span[4..], (ushort)n);
        BinaryPrimitives.WriteUInt16BigEndian(span[6..], (ushort)(pow * 16));
        BinaryPrimitives.WriteUInt16BigEndian(span[8..], (ushort)log);
        BinaryPrimitives.WriteUInt16BigEndian(span[10..], (ushort)(n * 16 - pow * 16));
        int pos = headerLen, recAt = 12, headAt = 0;
        foreach (var (tag, bytes) in kept)
        {
            bytes.CopyTo(font, pos);
            if (tag == "head") headAt = pos;
            Encoding.ASCII.GetBytes(tag).CopyTo(font, recAt);
            BinaryPrimitives.WriteUInt32BigEndian(span[(recAt + 4)..], Checksum(font, pos, (bytes.Length + 3) & ~3));
            BinaryPrimitives.WriteUInt32BigEndian(span[(recAt + 8)..], (uint)pos);
            BinaryPrimitives.WriteUInt32BigEndian(span[(recAt + 12)..], (uint)bytes.Length);
            pos += (bytes.Length + 3) & ~3;
            recAt += 16;
        }
        BinaryPrimitives.WriteUInt32BigEndian(span[(headAt + 8)..], 0xB1B0AFBA - Checksum(font, 0, font.Length));
        return font;

        int InFont(int number) => second is not null && second.TryGetValue(number, out int glyph) ? glyph : number;
    }

    /// <summary>
    /// A glyph as it is stored without its instructions: in a font of another weight they would call for tables that are not in it. One that is
    /// damaged comes out as it is.
    /// </summary>
    private static byte[] WithoutInstructions(ReadOnlySpan<byte> glyph)
    {
        byte[] whole = glyph.ToArray();
        if (glyph.Length < 12) return whole;
        int contours = BinaryPrimitives.ReadInt16BigEndian(glyph);
        if (contours >= 0)
        {
            int at = 10 + 2 * contours;
            if (at + 2 > glyph.Length) return whole;
            int after = at + 2 + BinaryPrimitives.ReadUInt16BigEndian(glyph[at..]);
            return after > glyph.Length ? whole : [.. glyph[..at], 0, 0, .. glyph[after..]];
        }
        for (int at = 10; at + 4 <= glyph.Length;)
        {
            int flags = BinaryPrimitives.ReadUInt16BigEndian(glyph[at..]);
            BinaryPrimitives.WriteUInt16BigEndian(whole.AsSpan(at), (ushort)(flags & ~0x100));
            at += 4 + ((flags & 1) != 0 ? 4 : 2) + ((flags & 8) != 0 ? 2 : (flags & 0x40) != 0 ? 4 : (flags & 0x80) != 0 ? 8 : 0);
            if ((flags & 0x20) == 0) return at <= glyph.Length ? whole[..at] : whole;
        }
        return whole;
    }

    private static uint Checksum(byte[] d, int offset, int length)
    {
        uint sum = 0;
        for (int i = offset; i + 4 <= offset + length; i += 4) sum += BinaryPrimitives.ReadUInt32BigEndian(d.AsSpan(i));
        return sum;
    }
}
