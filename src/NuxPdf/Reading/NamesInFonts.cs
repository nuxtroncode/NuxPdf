using System.Buffers.Binary;
using System.Text;

namespace NuxPdf.Reading;

/// <summary>
/// What the program of a font says of its codes, for a font whose dictionary has no encoding: by the names of its glyphs, or by its table of Unicode characters.
/// Only what stands there is taken. A place beyond the end reads as 0, so that a damaged font says less and stops nothing.
/// </summary>
internal static class NamesInFonts
{
    /// <summary>The characters of the first 256 codes of a font with PostScript outlines (CFF, Adobe technical note 5176), or null where it cannot be read.</summary>
    /// <param name="font">The program: the table by itself, or in an OpenType font.</param>
    /// <param name="work">Counts what is gone through.</param>
    /// <param name="isStandard">It says that it has the standard encoding.</param>
    public static Dictionary<int, string?>? OfCff(byte[] font, ReadingWork work, out bool isStandard)
    {
        isStandard = false;
        long start = 0;
        if (font.AsSpan().StartsWith("OTTO"u8) && (start = Table(font, 0x43464620)) == 0) return null;
        int U8(long at) => at >= 0 && start + at < font.Length ? font[start + at] : 0;
        int U16(long at) => U8(at) << 8 | U8(at + 1);
        long Number(long at, int size) { long n = 0; for (int i = 0; i < size; i++) n = n << 8 | (uint)U8(at + i); return n; }
        // A list: how many it has, how long its places are, and where they are.
        (int Count, int Size, long At, long End) List(long at)
        {
            int count = U16(at), size = U8(at + 2);
            if (count == 0) return (0, 0, at, at + 2);
            if (size is 0 or > 4) return (-1, 0, at, at);
            long data = at + 3 + (count + 1L) * size - 1;
            return (count, size, at, data + Number(at + 3 + (long)count * size, size));
        }
        (long From, long To) Item((int Count, int Size, long At, long End) list, int which)
        {
            long data = list.At + 3 + (list.Count + 1L) * list.Size - 1, places = list.At + 3 + (long)which * list.Size;
            return (data + Number(places, list.Size), data + Number(places + list.Size, list.Size));
        }

        if (U8(0) != 1) return null;
        var names = List(U8(2));
        var tops = names.Count < 0 ? names : List(names.End);
        if (tops.Count < 1) return null;
        var strings = List(tops.End);
        long charset = 0, encoding = 0, glyphs = 0;
        var (from, to) = Item(tops, 0);
        var operands = new List<long>();
        // It ends where the data does, whatever the font claims, and so does each loop here.
        long length = font.Length - start, last = Math.Min(Math.Min(to, from + 10_000), length);
        work.Take(Math.Max(0, last - from));
        for (long at = from; at < last;)
        {
            int b = U8(at++);
            if (b is >= 32 and <= 246) operands.Add(b - 139);
            else if (b is >= 247 and <= 250) operands.Add((b - 247) * 256 + U8(at++) + 108);
            else if (b is >= 251 and <= 254) operands.Add(-(b - 251) * 256 - U8(at++) - 108);
            else if (b == 28) { operands.Add((short)U16(at)); at += 2; }
            else if (b == 29) { operands.Add((int)Number(at, 4)); at += 4; }
            else if (b == 30) { while (at < last && (U8(at) & 15) != 15 && U8(at) >> 4 != 15) at++; at++; operands.Add(0); }
            else
            {
                long value = operands.Count > 0 ? operands[^1] : 0;
                if (b == 12) { if (U8(at++) == 30) return null; }   // its glyphs have numbers and no names
                else if (b == 15) charset = value;
                else if (b == 16) encoding = value;
                else if (b == 17) glyphs = value;
                operands.Clear();
            }
        }
        if (encoding == 0) { isStandard = true; return null; }
        int count = glyphs > 0 ? List(glyphs).Count : 0;
        // The sets of the standard for small capitals and fractions are not told apart here.
        if (encoding < 4 || charset is 1 or 2 || charset < 0 || count < 1) return [];

        // The number of the name of each glyph that a code can have.
        var ids = new int[Math.Min(count, 256)];
        if (charset == 0) for (int i = 0; i < ids.Length; i++) ids[i] = i < 229 ? i : 0;
        else
        {
            int format = U8(charset);
            long at = charset + 1;
            for (int glyph = 1; glyph < ids.Length && format <= 2 && at < length;)
            {
                int first = U16(at), more = format == 0 ? 0 : format == 1 ? U8(at + 2) : U16(at + 2);
                at += format + 2;
                for (int i = 0; i <= more && glyph < ids.Length; i++) ids[glyph++] = first + i;
            }
        }
        string? Name(int id)
        {
            work.Take(50);
            if (id < 391) return Standard(id);
            if (id - 391 >= strings.Count) return null;
            var (at, end) = Item(strings, id - 391);
            if (end <= at || end - at > 200 || start + end > font.Length) return null;
            return GlyphNames.TextOf(Encoding.Latin1.GetString(font, (int)(start + at), (int)(end - at)));
        }
        var found = new Dictionary<int, string?>();
        int kind = U8(encoding), parts = U8(encoding + 1);
        long place = encoding + 2;
        for (int i = 0, glyph = 1; i < parts && place < length && glyph < ids.Length; i++)
        {
            int code = U8(place++), more = (kind & 127) == 1 ? U8(place++) : 0;
            for (int k = 0; k <= more && code + k < 256; k++, glyph++) if (glyph < ids.Length) found[code + k] = Name(ids[glyph]);
        }
        place = encoding + 2 + parts * ((kind & 127) == 1 ? 2L : 1);
        if ((kind & 128) != 0) for (int i = U8(place++); i > 0 && place < length; i--, place += 3) found[U8(place)] = Name(U16(place + 1));
        return found;
    }

    // The first names of the standard strings are the letters of the standard encoding in its order, then these. Those of small capitals follow, and are not known here.
    private const string AfterStandard = "¹¬µ™Ð½±Þ¼÷¦°þ¾²®−ð×³©ÁÂÄÀÅÃÇÉÊËÈÍÎÏÌÑÓÔÖÒÕŠÚÛÜÙÝŸŽáâäàåãçéêëèíîïìñóôöòõšúûüùýÿž";
    private static readonly string[] InOrder = [.. Enumerable.Range(32, 224).Select(code => GlyphNames.Standard("StandardEncoding", code)).OfType<string>(), .. AfterStandard.Select(c => c.ToString())];

    /// <summary>The character of a standard string by its number (appendix A of the note), or null.</summary>
    internal static string? Standard(int id) => id > 0 && id <= InOrder.Length ? InOrder[id - 1] : null;

    /// <summary>Where a table of a font in the SFNT format is, or 0.</summary>
    internal static long Table(byte[] font, uint tag)
    {
        if (font.Length < 12) return 0;
        for (int i = 0, at = 12; i < BinaryPrimitives.ReadUInt16BigEndian(font.AsSpan(4)) && at + 16 <= font.Length; i++, at += 16)
            if (BinaryPrimitives.ReadUInt32BigEndian(font.AsSpan(at)) == tag) return BinaryPrimitives.ReadUInt32BigEndian(font.AsSpan(at + 8));
        return 0;
    }

    /// <summary>What the names in the table "post" of a TrueType font say of its first glyphs, or null where it has none.</summary>
    public static Dictionary<int, string>? OfGlyphs(byte[] font, ReadingWork work)
    {
        long post = Table(font, 0x706F7374);
        int U16(long at) => at + 2 <= font.Length ? BinaryPrimitives.ReadUInt16BigEndian(font.AsSpan((int)at)) : 0;
        int version = post == 0 ? 0 : U16(post);
        if (post == 0 || version is not (1 or 2) || U16(post + 2) != 0) return null;
        var found = new Dictionary<int, string>();
        work.Take(1000);
        if (version == 1) { for (int i = 3; i < 258; i++) if (Macintosh(i) is { } text) found[i] = text; return found; }
        int count = (int)Math.Clamp((font.Length - post - 34) / 2, 0, U16(post + 32));
        // The names one after the other, each with its length before it.
        var places = new List<int>();
        for (long at = post + 34 + 2L * count; at < font.Length && places.Count < 65536; at += font[at] + 1) places.Add((int)at);
        // Any number of glyphs can have the same name, and it is looked up once.
        var texts = new Dictionary<int, string?>();
        work.Take(2L * count + places.Count);
        for (int glyph = 0; glyph < count; glyph++)
        {
            int which = U16(post + 34 + 2L * glyph), own = which - 258;
            string? text = own < 0 ? Macintosh(which) : null;
            if (own >= 0 && own < places.Count && !texts.TryGetValue(own, out text) && font[places[own]] is > 0 and < 200 and var length && places[own] + 1 + length <= font.Length)
            {
                work.Take(50);
                texts[own] = text = GlyphNames.TextOf(Encoding.Latin1.GetString(font, places[own] + 1, length));
            }
            if (text is not null) found[glyph] = text;
        }
        return found;
    }

    // The order of the glyphs that Macintosh fonts have (OpenType, "post"): the characters of its encoding, and these.
    private const string AfterMacintosh = "ŁłŠšŽž¦ÐðÝýÞþ−×¹²³½¼¾₣ĞğİŞşĆćČčđ";

    /// <summary>The character of a glyph in the order that Macintosh fonts have, or null.</summary>
    internal static string? Macintosh(int glyph) => glyph switch
    {
        < 3 or > 257 => null,
        < 98 => ((char)(glyph + 29)).ToString(),
        172 => " ",
        189 => "¤",
        < 226 => GlyphNames.Standard("MacRomanEncoding", glyph + 30),
        _ => AfterMacintosh[glyph - 226].ToString(),
    };
}
