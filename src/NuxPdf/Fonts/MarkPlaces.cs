using System.Buffers.Binary;
using System.Collections.Concurrent;

namespace NuxPdf.Fonts;

/// <summary>
/// Where a font wants the marks of a Hebrew letter, such as its vowel points: what the features "mark" and "mkmk" of its table GPOS say of a letter and
/// what stands on and beneath it (OpenType 1.9.1, "GPOS"). A table that cannot be read counts as none.
/// </summary>
internal sealed class MarkPlaces
{
    /// <summary>The Hebrew letters with a point that Unicode has a character for: the letter, the point, the character. (UnicodeData.txt of Unicode 17.0.0.)</summary>
    private const string Pointed =
        "\u05D0\u05BC\uFB30\u05D1\u05BC\uFB31\u05D2\u05BC\uFB32\u05D3\u05BC\uFB33\u05D4\u05BC\uFB34" +
        "\u05D5\u05B9\uFB4B\u05D5\u05BC\uFB35\u05D6\u05BC\uFB36\u05D8\u05BC\uFB38\u05D9\u05B4\uFB1D\u05D9\u05BC\uFB39\u05DA\u05BC\uFB3A\u05DB\u05BC\uFB3B" +
        "\u05DC\u05BC\uFB3C\u05DE\u05BC\uFB3E\u05E0\u05BC\uFB40\u05E1\u05BC\uFB41\u05E3\u05BC\uFB43\u05E4\u05BC\uFB44" +
        "\u05E6\u05BC\uFB46\u05E7\u05BC\uFB47\u05E8\u05BC\uFB48\u05E9\u05BC\uFB49\u05E9\u05C1\uFB2A\u05E9\u05C2\uFB2B\u05EA\u05BC\uFB4A" +
        "\u05F2\u05B7\uFB1F\uFB49\u05C1\uFB2C\uFB49\u05C2\uFB2D\uFB2A\u05BC\uFB2C\uFB2B\u05BC\uFB2D";

    /// <summary>Whether fonts tend to draw a letter and its one mark in a glyph that no character stands for: the last form of kaf with sheva or qamats, and lamed with holam.</summary>
    public static bool HasNoCharacter(int letter, int mark) => (letter, mark) is (0x5DA, 0x5B0 or 0x5B8) or (0x5DC or 0xFB3C, 0x5B9);

    /// <summary>The character for a Hebrew letter with a point, or -1. NFC takes it apart, so that no text has it by itself, but fonts have a glyph for it.</summary>
    public static int Join(int letter, int mark)
    {
        for (int i = 0; i < Pointed.Length; i += 3) if (Pointed[i] == letter && Pointed[i + 1] == mark) return Pointed[i + 2];
        return -1;
    }

    /// <summary>The order in which the marks of a Hebrew letter are put to it: what is in or on the letter first, then what is beneath it. The text may have them in another.</summary>
    public static int Rank(int mark) => mark switch
    {
        0x5C1 => 0, 0x5C2 => 1, 0x5BC => 2, 0x5BF => 3, 0x5B9 or 0x5BA => 4, 0x5B1 => 5, 0x5B2 => 6, 0x5B3 => 7, 0x5B5 => 8, 0x5B6 => 9, 0x5B7 => 10,
        0x5B8 or 0x5C7 => 11, 0x5B0 => 12, 0x5B4 => 13, 0x5BB => 14, 0x5BD => 15, _ => 16,
    };

    private const uint Hebrew = 0x68656272;

    /// <summary>The most letters with marks that are kept.</summary>
    private const int MostKept = 4096;

    private readonly MarkLookups _lookups;
    private readonly ConcurrentDictionary<string, (int X, int Y)[]> _known = new();
    private readonly ConcurrentDictionary<(int, int), int> _together = new();

    public MarkPlaces(MarkLookups lookups) => _lookups = lookups;

    /// <summary>
    /// How far the origin of each mark is from that of its letter, in units of the font. The first glyph is the letter, and the others are its marks,
    /// in the order of <see cref="Rank"/>. A mark that the font places only beside certain others goes by the same anchors where it is without them. One that
    /// it says nothing of has its origin where the letter has it, as its outline is made for that.
    /// </summary>
    public (int X, int Y)[] Of(int[] glyphs)
    {
        if (glyphs.Length > MarkLookups.MostGlyphs) return new (int X, int Y)[glyphs.Length];
        string key = string.Create(glyphs.Length, glyphs, static (to, from) => { for (int i = 0; i < to.Length; i++) to[i] = (char)from[i]; });
        if (_known.TryGetValue(key, out var known)) return known;
        var given = new MarkLookups.One[glyphs.Length];
        for (int i = 0; i < given.Length; i++) given[i] = new() { Glyph = glyphs[i], From = i, To = i, Mark = i > 0 };
        var all = _lookups.Of(Hebrew, given, shapes: false, advance: null);
        _lookups.PlaceTheRest(all);
        known = [.. all.Select(one => (one.X, one.Y))];
        if (_known.Count < MostKept) _known.TryAdd(key, known);
        return known;
    }

    /// <summary>The glyph that the font draws for two glyphs together, or -1. It is asked for the few pairs of <see cref="HasNoCharacter"/> alone, which are the same in every script.</summary>
    public int Together(int first, int second) => _together.GetOrAdd((first, second), static (both, lookups) => lookups.Together(both.Item1, both.Item2), _lookups);

    /// <summary>Where the second part stands in a glyph that is made of two others, the first of them where it is by itself; null for any other glyph. It is given the data of the glyph.</summary>
    public static (int X, int Y)? SecondIn(ReadOnlySpan<byte> glyph, int first, int second)
    {
        // The parts begin behind the ten bytes of the header. The flags: 1 for offsets of two bytes each, 2 for offsets at all, 8, 0x40 and 0x80 for a part of another size, 0x20 for more parts.
        if (glyph.Length < 10 || glyph[0] < 0x80 || Part(glyph[10..], first) is not { At: (0, 0), Next: > 0 and var next }) return null;
        return Part(glyph[(10 + next)..], second)?.At;

        static ((int X, int Y) At, int Next)? Part(ReadOnlySpan<byte> part, int wanted)
        {
            if (part.Length < 6) return null;
            int flags = BinaryPrimitives.ReadUInt16BigEndian(part), end = (flags & 1) != 0 ? 8 : 6;
            if ((flags & 2) == 0 || (flags & 0xC8) != 0 || part.Length < end || BinaryPrimitives.ReadUInt16BigEndian(part[2..]) != wanted) return null;
            return ((flags & 1) != 0 ? (BinaryPrimitives.ReadInt16BigEndian(part[4..]), BinaryPrimitives.ReadInt16BigEndian(part[6..])) : ((sbyte)part[4], (sbyte)part[5]), (flags & 0x20) != 0 ? end : -1);
        }
    }
}
