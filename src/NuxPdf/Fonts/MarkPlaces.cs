using System.Buffers.Binary;
using System.Collections.Concurrent;

namespace NuxPdf.Fonts;

/// <summary>
/// Where a font wants the marks of a Hebrew letter, such as its vowel points: what the features "mark" and "mkmk" of its table GPOS say of a letter and
/// what stands on and beneath it (OpenType 1.9.1, "GPOS"). A table that cannot be read counts as none.
/// </summary>
/// <remarks>
/// A small table can point at one part of itself many thousand times over. So the steps are counted, for each letter with its marks, and what a font says of one is kept. A font with
/// several letters that take more steps than any real one is damaged, and says nothing from then on.
/// </remarks>
internal sealed class MarkPlaces
{
    /// <summary>The Hebrew letters with a point that Unicode has a character for: the letter, the point, the character. (UnicodeData.txt of Unicode 17.0.0.)</summary>
    private const string Pointed =
        "\u05D0\u05BC\uFB30\u05D1\u05BC\uFB31\u05D2\u05BC\uFB32\u05D3\u05BC\uFB33\u05D4\u05BC\uFB34" +
        "\u05D5\u05B9\uFB4B\u05D5\u05BC\uFB35\u05D6\u05BC\uFB36\u05D8\u05BC\uFB38\u05D9\u05B4\uFB1D\u05D9\u05BC\uFB39\u05DA\u05BC\uFB3A\u05DB\u05BC\uFB3B" +
        "\u05DC\u05BC\uFB3C\u05DE\u05BC\uFB3E\u05E0\u05BC\uFB40\u05E1\u05BC\uFB41\u05E3\u05BC\uFB43\u05E4\u05BC\uFB44" +
        "\u05E6\u05BC\uFB46\u05E7\u05BC\uFB47\u05E8\u05BC\uFB48\u05E9\u05BC\uFB49\u05E9\u05C1\uFB2A\u05E9\u05C2\uFB2B\u05EA\u05BC\uFB4A" +
        "\uFB49\u05C1\uFB2C\uFB49\u05C2\uFB2D\uFB2A\u05BC\uFB2C\uFB2B\u05BC\uFB2D";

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

    /// <summary>The most steps for one letter with its marks. The fonts there are take some hundred.</summary>
    private const int MostSteps = 20_000;
    /// <summary>The most steps to find out which lookups there are.</summary>
    private const int MostToBegin = 200_000;
    /// <summary>How many letters may take too many steps.</summary>
    private const int MostTooLong = 8;
    /// <summary>The most marks of a letter that the font is asked for, and the most letters with marks that are kept.</summary>
    private const int MostMarks = 32, MostKept = 4096;

    private readonly ReadOnlyMemory<byte> _gpos, _gsub;
    private readonly int _lookups;
    private readonly int[] _wanted = [];
    private readonly ConcurrentDictionary<string, (int X, int Y)[]> _known = new();
    private readonly ConcurrentDictionary<(int, int), int> _together = new();
    private int _tooLong;

    /// <param name="gpos">The font's table of that name, and nothing else of the file, so that nothing is read outside it.</param>
    /// <param name="gsub">The same, or empty.</param>
    public MarkPlaces(ReadOnlyMemory<byte> gpos, ReadOnlyMemory<byte> gsub)
    {
        (_gpos, _gsub) = (gpos, gsub);
        var d = new Reader(gpos.Span, MostToBegin);
        try
        {
            int features = d.U16(6);
            _lookups = d.U16(8);
            var wanted = new SortedSet<int>();
            foreach (int i in FeaturesOf(ref d, d.U16(4)) ?? Enumerable.Range(0, d.U16(features)))
            {
                int at = features + 2 + 6 * i;
                if (d.U32(at) is not (0x6D61726B or 0x6D6B6D6B)) continue;    // "mark" and "mkmk"
                int feature = features + d.U16(at + 4);
                for (int k = 0; k < d.U16(feature + 2); k++) if (d.U16(feature + 4 + 2 * k) is var lookup && lookup < d.U16(_lookups)) wanted.Add(lookup);
            }
            _wanted = [.. wanted];
        }
        catch (Exception e) when (e is ArgumentOutOfRangeException or TooLong) { }
    }

    /// <summary>The features that the font has for Hebrew, or else for scripts it does not name, or null where it says neither.</summary>
    private static List<int>? FeaturesOf(ref Reader d, int scripts)
    {
        foreach (uint wanted in (ReadOnlySpan<uint>)[0x68656272, 0x44464C54])   // "hebr" and "DFLT"
            for (int i = 0; i < d.U16(scripts); i++)
            {
                if (d.U32(scripts + 2 + 6 * i) != wanted) continue;
                int script = scripts + d.U16(scripts + 6 + 6 * i);
                if (d.U16(script) == 0) continue;
                int language = script + d.U16(script);
                var all = new List<int>();
                for (int k = 0; k < d.U16(language + 4); k++) all.Add(d.U16(language + 6 + 2 * k));
                return all;
            }
        return null;
    }

    /// <summary>
    /// How far the origin of each mark is from that of its letter, in units of the font. The first glyph is the letter, and the others are its marks,
    /// in the order of <see cref="Rank"/>. A mark that the font places only beside certain others goes by the same anchors where it is without them. One that
    /// it says nothing of has its origin where the letter has it, as its outline is made for that.
    /// </summary>
    public (int X, int Y)[] Of(int[] glyphs)
    {
        if (_wanted.Length == 0 && _lookups == 0 || glyphs.Length > MostMarks + 1 || Volatile.Read(ref _tooLong) >= MostTooLong) return new (int X, int Y)[glyphs.Length];
        string key = string.Create(glyphs.Length, glyphs, static (to, from) => { for (int i = 0; i < to.Length; i++) to[i] = (char)from[i]; });
        if (_known.TryGetValue(key, out var known)) return known;
        known = Find(glyphs);
        if (_known.Count < MostKept) _known.TryAdd(key, known);
        return known;
    }

    private (int X, int Y)[] Find(ReadOnlySpan<int> glyphs)
    {
        var d = new Reader(_gpos.Span, MostSteps);
        var places = new (int X, int Y)[glyphs.Length];
        var placed = new bool[glyphs.Length];
        try
        {
            foreach (int index in _wanted)
                for (int at = 0; at < glyphs.Length; at++) placed[at] |= Apply(ref d, index, glyphs, at, places, inContext: false);
            for (int at = 1; at < glyphs.Length; at++)
                for (int index = 0; index < d.U16(_lookups) && !placed[at]; index++) placed[at] = Kind(ref d, index) == 4 && Apply(ref d, index, glyphs, at, places, inContext: false);
        }
        catch (ArgumentOutOfRangeException) { }
        catch (TooLong)
        {
            Interlocked.Increment(ref _tooLong);
            Array.Clear(places);
        }
        return places;
    }

    private int Kind(ref Reader d, int index)
    {
        int lookup = _lookups + d.U16(_lookups + 2 + 2 * index);
        return d.U16(lookup) == 9 && d.U16(lookup + 4) > 0 ? d.U16(lookup + d.U16(lookup + 6) + 2) : d.U16(lookup);
    }

    // The kinds of lookup that say where a mark stands: a move (1), a mark at its letter (4) and at another mark (6), and where one of these counts (8).
    private bool Apply(ref Reader d, int index, ReadOnlySpan<int> glyphs, int at, (int X, int Y)[] places, bool inContext)
    {
        if (index >= d.U16(_lookups)) return false;
        int lookup = _lookups + d.U16(_lookups + 2 + 2 * index);
        for (int k = 0; k < d.U16(lookup + 4); k++)
        {
            int type = d.U16(lookup), t = lookup + d.U16(lookup + 6 + 2 * k);
            if (type == 9) (type, t) = (d.U16(t + 2), t + (int)d.U32(t + 4));
            if (type == 8 && !inContext && d.U16(t) == 3 && Context(ref d, t, glyphs, at, places)) return true;
            if (type is not (1 or 4 or 6)) continue;
            int one = Coverage(ref d, t + d.U16(t + 2), glyphs[at]);
            if (one < 0) continue;
            if (type == 1)
            {
                // The values that are there follow one another: X, Y and others that move no mark.
                int format = d.U16(t + 4), value = t + 6 + (d.U16(t) == 2 ? 2 + one * 2 * System.Numerics.BitOperations.PopCount((uint)format) : 0);
                if ((format & 1) != 0) { places[at].X += d.S16(value); value += 2; }
                if ((format & 2) != 0) places[at].Y += d.S16(value);
                return true;
            }
            for (int to = type == 4 ? 0 : at - 1; at > 0 && to >= (type == 4 ? 0 : 1); to--)
            {
                int other = Coverage(ref d, t + d.U16(t + 4), glyphs[to]);
                if (other < 0) continue;
                int classes = d.U16(t + 6), marks = t + d.U16(t + 8), others = t + d.U16(t + 10);
                int own = marks + d.U16(marks + 4 + 4 * one), anchor = d.U16(others + 2 + 2 * (other * classes + d.U16(marks + 2 + 4 * one)));
                if (anchor == 0) continue;
                places[at] = (places[to].X + d.S16(others + anchor + 2) - d.S16(own + 2), places[to].Y + d.S16(others + anchor + 4) - d.S16(own + 4));
                return true;
            }
        }
        return false;
    }

    // What has to stand before, here and after, each as a list of the glyphs that may, and which lookups count then.
    private bool Context(ref Reader d, int t, ReadOnlySpan<int> glyphs, int at, (int X, int Y)[] places)
    {
        int p = t + 2, input = 0;
        for (int part = 0; part < 3; part++)
        {
            int count = d.U16(p);
            for (int i = 0; i < count; i++)
            {
                int k = part == 0 ? at - 1 - i : part == 1 ? at + i : at + input + i;
                if (k < 0 || k >= glyphs.Length || Coverage(ref d, t + d.U16(p + 2 + 2 * i), glyphs[k]) < 0) return false;
            }
            if (part == 1) input = count;
            p += 2 + 2 * count;
        }
        for (int i = 0; i < d.U16(p); i++) if (at + d.U16(p + 2 + 4 * i) is var k && k < glyphs.Length) Apply(ref d, d.U16(p + 4 + 4 * i), glyphs, k, places, inContext: true);
        return true;
    }

    private static int Coverage(ref Reader d, int at, int glyph)
    {
        int low = 0, high = d.U16(at + 2) - 1;
        bool ranges = d.U16(at) == 2;
        while (low <= high)
        {
            int middle = (low + high) / 2, entry = at + 4 + middle * (ranges ? 6 : 2);
            if (glyph < d.U16(entry)) high = middle - 1;
            else if (glyph > d.U16(ranges ? entry + 2 : entry)) low = middle + 1;
            else return ranges ? d.U16(entry + 4) + glyph - d.U16(entry) : middle;
        }
        return -1;
    }

    /// <summary>
    /// The glyph that the font draws for two glyphs together, or -1: a ligature of its table GSUB. It is asked for the few pairs of
    /// <see cref="HasNoCharacter"/> alone, which are the same in every script.
    /// </summary>
    public int Together(int first, int second) => _together.GetOrAdd((first, second), FindTogether);

    private int FindTogether((int First, int Second) both)
    {
        var (first, second) = both;
        var d = new Reader(_gsub.Span, MostToBegin);
        try
        {
            int lookups = d.U16(8);
            for (int i = 0; i < d.U16(lookups); i++)
            {
                int lookup = lookups + d.U16(lookups + 2 + 2 * i);
                for (int k = 0; k < d.U16(lookup + 4); k++)
                {
                    int type = d.U16(lookup), t = lookup + d.U16(lookup + 6 + 2 * k);
                    if (type == 7) (type, t) = (d.U16(t + 2), t + (int)d.U32(t + 4));
                    if (type != 4 || Coverage(ref d, t + d.U16(t + 2), first) is not (>= 0 and var at)) continue;
                    int set = t + d.U16(t + 6 + 2 * at);
                    for (int n = 0; n < d.U16(set); n++)
                        if (set + d.U16(set + 2 + 2 * n) is var ligature && d.U16(ligature + 2) == 2 && d.U16(ligature + 4) == second) return d.U16(ligature);
                }
            }
        }
        catch (Exception e) when (e is ArgumentOutOfRangeException or TooLong) { }
        return -1;
    }

    /// <summary>Where the second part stands in a glyph that is made of two others, the first of them where it is by itself; null for any other glyph. It is given the data of the glyph.</summary>
    public static (int X, int Y)? SecondIn(ReadOnlySpan<byte> glyph, int first, int second)
    {
        var d = new Reader(glyph, 100);
        try
        {
            if (d.S16(0) >= 0) return null;
            int p = 10;
            var (firstAt, next) = Part(ref d, p, first);
            if (firstAt is not (0, 0) || next < 0) return null;
            return Part(ref d, next, second).At;

            // The flags: 1 for offsets of two bytes each, 2 for offsets at all, 8, 0x40 and 0x80 for a part of another size, 0x20 for more parts.
            static ((int, int)? At, int Next) Part(ref Reader d, int p, int wanted)
            {
                int flags = d.U16(p), end = p + ((flags & 1) != 0 ? 8 : 6);
                if ((flags & 2) == 0 || (flags & 0xC8) != 0 || d.U16(p + 2) != wanted) return (null, -1);
                return ((flags & 1) != 0 ? (d.S16(p + 4), d.S16(p + 6)) : ((sbyte)(d.U16(p + 4) >> 8), (sbyte)d.U16(p + 4)), (flags & 0x20) != 0 ? end : -1);
            }
        }
        catch (ArgumentOutOfRangeException) { return null; }
    }

    /// <summary>The font took more steps than it may.</summary>
    private sealed class TooLong : Exception;

    /// <summary>One table, or a part of one, read with every position checked against its length, and with each number that is read counted.</summary>
    private ref struct Reader(ReadOnlySpan<byte> bytes, int most)
    {
        private readonly ReadOnlySpan<byte> _bytes = bytes;
        private int _left = most;

        public int U16(int at) => BinaryPrimitives.ReadUInt16BigEndian(From(at));
        public int S16(int at) => BinaryPrimitives.ReadInt16BigEndian(From(at));
        public uint U32(int at) => BinaryPrimitives.ReadUInt32BigEndian(From(at));

        private ReadOnlySpan<byte> From(int at) => --_left < 0 ? throw new TooLong() : _bytes[at..];
    }
}
