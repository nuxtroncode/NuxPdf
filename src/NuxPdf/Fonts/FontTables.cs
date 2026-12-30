using System.Buffers.Binary;
using System.Globalization;

namespace NuxPdf.Fonts;

/// <summary>
/// One table of a font file, or any piece of one, read with every position checked against its length. A
/// read outside it throws <see cref="PdfNotSupportedException"/> with the table's name: that is how a table
/// that is cut short, or that points outside itself, is refused.
/// </summary>
internal readonly ref struct FontTable
{
    private readonly ReadOnlySpan<byte> _bytes;

    /// <param name="bytes">The bytes of the table, from its first to its last.</param>
    /// <param name="tag">The four letters the font's list of tables calls it by, such as "cmap".</param>
    public FontTable(ReadOnlySpan<byte> bytes, string tag)
    {
        _bytes = bytes;
        Tag = tag;
    }

    public string Tag { get; }
    public int Length => _bytes.Length;

    public byte U8(long at) => Bytes(at, 1)[0];
    public sbyte S8(long at) => (sbyte)Bytes(at, 1)[0];
    public ushort U16(long at) => BinaryPrimitives.ReadUInt16BigEndian(Bytes(at, 2));
    public short S16(long at) => BinaryPrimitives.ReadInt16BigEndian(Bytes(at, 2));
    public uint U32(long at) => BinaryPrimitives.ReadUInt32BigEndian(Bytes(at, 4));

    private ReadOnlySpan<byte> Bytes(long at, int count)
    {
        if (at < 0 || at > _bytes.Length - count)
            throw CutShort(Tag, at, _bytes.Length);
        return _bytes.Slice((int)at, count);
    }

    /// <summary>
    /// Checks that a list the table claims to hold lies inside it, before anything is read from the list or
    /// made as large as it.
    /// </summary>
    /// <param name="at">Where the list starts.</param>
    /// <param name="count">How many entries the table says the list has.</param>
    /// <param name="size">The bytes of one entry.</param>
    /// <param name="what">The entries in the plural, for the message: "character ranges".</param>
    public void Holds(long at, long count, int size, string what)
    {
        if (at < 0 || count < 0 || at > _bytes.Length || count > (_bytes.Length - at) / Math.Max(1, size))
            throw Damaged($"it claims {Number(count)} {what} of {size} bytes each at byte {Number(at)}, and it is {Number(_bytes.Length)} bytes long.");
    }

    /// <summary>The error for a table that is read outside itself: it ends early, or something in it points past its end.</summary>
    /// <param name="tag">The four letters of the table.</param>
    /// <param name="at">The byte of the table that was to be read.</param>
    /// <param name="length">The length of the table.</param>
    public static PdfNotSupportedException CutShort(string tag, long at, long length) =>
        new($"The font's '{tag}' table is cut short or damaged: it points at byte {Number(at)} of itself, and it is {Number(length)} bytes long.");

    /// <summary>The error for something in the table that cannot be so. <paramref name="found"/> ends the sentence "The font's table is damaged: ...".</summary>
    public PdfNotSupportedException Damaged(string found) => new($"The font's '{Tag}' table is damaged: {found}");

    /// <summary>A number as it is written in a message: with commas between the thousands, whatever the culture of the thread.</summary>
    public static string Number(long value) => value.ToString("N0", CultureInfo.InvariantCulture);

    /// <summary>
    /// The four bytes that name a table, as they are written in a message. They come out of the file, and a
    /// message may end in a log or on a terminal: so a byte that is not a letter, a digit, a space or a
    /// common sign is written as a backslash, an x and its two hexadecimal digits, and so are the
    /// backslash and the quotation mark the name stands between.
    /// </summary>
    public static string Shown(ReadOnlySpan<byte> tag)
    {
        var shown = new System.Text.StringBuilder(tag.Length);
        foreach (byte b in tag)
            if (b is >= 0x20 and < 0x7F and not ((byte)'\\' or (byte)'\'')) shown.Append((char)b);
            else shown.Append(CultureInfo.InvariantCulture, $"\\x{b:X2}");
        return shown.ToString();
    }
}

/// <summary>
/// The character map of a font: which glyph stands for which character. The same code checks the map when a
/// font is registered and reads it when the font is loaded, so the two cannot disagree.
/// </summary>
/// <remarks>
/// <para>
/// A map is kept as the font file gives it, so that it takes memory in proportion to the file. The kind of
/// map that large fonts have (format 12) is a list of runs: a first and a last character, and the glyph of the
/// first; the glyphs of the others follow it. Seventeen runs can name every character there is, so such a map
/// is kept as its runs. The other kind (format 4) holds 65,536 characters at the most, whose glyphs need not
/// follow one another, and is kept as a glyph for each character, as is a map of one row of characters (format 6).
/// </para>
/// <para>
/// Searching the runs for every character of a text would be slower than looking the character up, so the
/// glyphs of the characters that are asked for are written out, 256 characters to a page, when a character
/// of the page is first asked for. Text is made of the characters of a few pages. A page is 512 bytes, and
/// all the pages there can be are 2.3 MB.
/// </para>
/// <para>
/// A map is used by any number of threads at once. A page is filled before it is put where the others
/// can see it, and two threads that make the same page make the same one.
/// </para>
/// </remarks>
internal sealed class CharacterMap
{
    /// <summary>
    /// The ranges of a character map may not add up to more characters than this, which is every character
    /// there is (U+0000 to U+10FFFF). A map of well-formed ranges cannot hold more; one that does repeats
    /// its ranges, and is refused. This is what bounds the time a character map can cost.
    /// </summary>
    internal const int MostCharacters = 0x110000;

    /// <summary>
    /// How good a character map of a font is for reading Unicode text: the higher the better, and below zero
    /// for one that cannot be used.
    /// </summary>
    internal static int Score(int platform, int encoding, int format) => (platform, encoding, format) switch
    {
        (3, 10, 12) or (0, 4, 12) or (0, 6, 12) => 5,
        (3, 1, 4) => 4,
        (0, _, 4) => 3,
        (3, 0, 4) => 2,
        // Formats that belong to another encoding. They read the same, and are used where there is nothing better.
        (3, 1, 12) or (0, not 5, 12) or (3, 10, 4) => 1,
        (3, 1 or 10, 6) or (0, not 5, 6) => 0,
        _ => -1,
    };

    /// <summary>Whether a map is one for Unicode text, by the system and the encoding it is for. The list of variants of characters (platform 0, encoding 5) is no map.</summary>
    private static bool IsForUnicode(int platform, int encoding) => platform == 0 && encoding != 5 || platform == 3 && encoding is 1 or 10;

    /// <summary>
    /// The refusal of a font of whose maps none has a <see cref="Score(int, int, int)"/>: it says which map for Unicode
    /// the font has, where it has one.
    /// </summary>
    /// <param name="maps">The platform, the encoding and the format of each map.</param>
    internal static PdfNotSupportedException NoneToUse(IEnumerable<(int Platform, int Encoding, int Format)> maps)
    {
        foreach (var (platform, encoding, format) in maps)
            if (IsForUnicode(platform, encoding))
                return new(PdfWarningLog.Say($"The font's Unicode character map is of a kind that NuxPdf does not read: format {format} for platform {platform} and encoding {encoding}."));
        return new("Font has no Unicode character map.");
    }

    /// <summary>Characters from <paramref name="First"/> to <paramref name="Last"/>, whose glyphs follow one another from <paramref name="Glyph"/> on.</summary>
    /// <param name="First">The first character of the run.</param>
    /// <param name="Last">The last character of the run, which the run holds too.</param>
    /// <param name="Glyph">The glyph of the first character; each character after it has the next glyph.</param>
    /// <param name="Order">The place of the run in the file. Of two runs that hold one character, the later one counts.</param>
    private readonly record struct Run(int First, int Last, int Glyph, int Order);

    // The runs in the order of their characters; no two hold the same character.
    private readonly int[] _first, _last, _glyph;
    // The glyphs of the characters of the runs, 256 to a page, for the pages that have been asked for. A
    // glyph is a number below 65,536: the runs are cut off at the glyphs the font has.
    private readonly ushort[]?[] _pages;
    private static readonly ushort[] NoGlyphs = new ushort[256];
    // Or a glyph for each character.
    private readonly Dictionary<int, int>? _each;

    private CharacterMap(bool symbol, List<Run> runs, Dictionary<int, int>? each)
    {
        Symbol = symbol;
        _each = each;
        _first = new int[runs.Count];
        _last = new int[runs.Count];
        _glyph = new int[runs.Count];
        for (int i = 0; i < runs.Count; i++) (_first[i], _last[i], _glyph[i]) = (runs[i].First, runs[i].Last, runs[i].Glyph);
        // A place for every page up to the one of the last character: 35 KB when that is the last character there is.
        _pages = new ushort[]?[runs.Count == 0 ? 0 : (runs[^1].Last >> 8) + 1];
    }

    /// <summary>True for a symbol font, whose characters are at U+F000 and up.</summary>
    public bool Symbol { get; }

    /// <summary>How many runs and single characters the map is kept as: what its memory goes with.</summary>
    internal int Entries => _first.Length + (_each?.Count ?? 0);

    /// <summary>The glyph of a character; 0, the glyph for a character that is missing, when the font has none for it.</summary>
    public int GlyphOf(int codePoint)
    {
        if (_each is not null) return _each.TryGetValue(codePoint, out int glyph) ? glyph : 0;
        int number = codePoint >> 8;
        // A character after the last one of the map, or a number below zero, which is no character.
        if ((uint)number >= (uint)_pages.Length) return 0;
        ushort[] page = Volatile.Read(ref _pages[number]) ?? MakePage(number);
        return page[codePoint & 0xFF];
    }

    /// <summary>The characters that have a glyph together with another character, in order.</summary>
    public int[] SharingAGlyph()
    {
        var first = new Dictionary<int, int>(); // the first character of each glyph, and -1 once there was a second
        var sharing = new List<int>();
        void Take(int c, int glyph)
        {
            if (glyph == 0 || first.TryAdd(glyph, c)) return;
            if (first[glyph] is >= 0 and var other) sharing.Add(other);
            first[glyph] = -1;
            sharing.Add(c);
        }
        foreach (var (c, glyph) in _each ?? []) Take(c, glyph);
        for (int run = 0; run < _first.Length; run++)
            for (int c = _first[run]; c <= _last[run]; c++) Take(c, _glyph[run] + (c - _first[run]));
        sharing.Sort();
        return sharing.ToArray();
    }

    /// <summary>Writes out the glyphs of the 256 characters of a page, from the runs.</summary>
    private ushort[] MakePage(int number)
    {
        int from = number << 8, to = from + 255;
        // The first run that ends at the first character of the page or after it. The runs are apart and in
        // order, so their last characters are in order too.
        int low = 0, high = _last.Length;
        while (low < high)
        {
            int middle = (low + high) >>> 1;
            if (_last[middle] < from) low = middle + 1;
            else high = middle;
        }
        ushort[]? page = null;
        for (int run = low; run < _first.Length && _first[run] <= to; run++)
        {
            page ??= new ushort[256];
            for (int c = Math.Max(_first[run], from), last = Math.Min(_last[run], to); c <= last; c++)
                page[c - from] = (ushort)(_glyph[run] + (c - _first[run]));
        }
        // A page that no run reaches is the same for every font.
        page ??= NoGlyphs;
        Volatile.Write(ref _pages[number], page);
        return page;
    }

    /// <summary>
    /// Checks the font's 'cmap' table and, when <paramref name="keep"/> is set, reads the map out of it.
    /// </summary>
    /// <param name="data">The bytes that hold the table: the whole font file, or the table alone.</param>
    /// <param name="at">Where the table starts in <paramref name="data"/>.</param>
    /// <param name="length">The length of the table.</param>
    /// <param name="numGlyphs">How many glyphs the font has; a character that is mapped to a glyph beyond them has no glyph.</param>
    /// <param name="keep">False to check the table only, which reads no glyph numbers and makes nothing.</param>
    /// <returns>The map; null when <paramref name="keep"/> is false.</returns>
    /// <exception cref="PdfNotSupportedException">The table is damaged, or it has no map for Unicode text.</exception>
    public static CharacterMap? Read(ReadOnlySpan<byte> data, int at, int length, int numGlyphs, bool keep)
    {
        // A font has 65,535 glyphs at the most (the number is two bytes of its 'maxp' table), so a glyph is a
        // number that two bytes hold. The map relies on it.
        numGlyphs = Math.Min(numGlyphs, 0xFFFF);
        var table = new FontTable(data.Slice(at, length), "cmap");
        int maps = table.U16(2);
        table.Holds(4, maps, 8, "character maps");
        long best = -1;
        int bestScore = -1;
        bool symbol = false;
        var unread = new List<(int, int, int)>();
        for (int i = 0; i < maps; i++)
        {
            int record = 4 + i * 8;
            int platform = table.U16(record), encoding = table.U16(record + 2);
            long sub = table.U32(record + 4);
            int format = table.U16(sub), score = Score(platform, encoding, format);
            if (score < 0) unread.Add((platform, encoding, format));
            if (score > bestScore) (bestScore, best, symbol) = (score, sub, platform == 3 && encoding == 0);
        }
        if (best < 0) throw NoneToUse(unread);

        long characters = 0;
        if (table.U16(best) == 12)
        {
            long groups = table.U32(best + 12);
            table.Holds(best + 16, groups, 12, "groups of characters");
            var runs = keep ? new List<Run>() : null;
            bool inOrder = true;
            for (long g = 0; g < groups; g++)
            {
                long record = best + 16 + g * 12;
                // A character beyond the last one there is cannot be asked for, so the range ends there.
                long start = table.U32(record), end = Math.Min(table.U32(record + 4), MostCharacters - 1), glyph = table.U32(record + 8);
                if (start > end) continue;
                characters += end - start + 1;
                if (characters > MostCharacters) throw TooManyCharacters(table);
                if (runs is null) continue;
                // The glyphs of a group follow one another, so the group is of no use from the first one the font does not have.
                end = Math.Min(end, start + (numGlyphs - 1 - glyph));
                // Glyph 0 is the one for a character that is missing: a character that is given it has no glyph.
                if (glyph == 0) (start, glyph) = (start + 1, 1);
                if (start > end) continue;
                if (runs.Count > 0 && start <= runs[^1].Last) inOrder = false;
                runs.Add(new Run((int)start, (int)end, (int)glyph, runs.Count));
            }
            // The format wants the groups in the order of their characters, and apart. A map that is made so is kept as it is.
            return runs is null ? null : new CharacterMap(false, inOrder ? runs : Apart(runs), null);
        }

        var each = keep ? new Dictionary<int, int>() : null;
        if (table.U16(best) == 6)
        {
            // Format 6: the first character, and a glyph for it and for each character after it.
            int first = table.U16(best + 6), count = table.U16(best + 8);
            table.Holds(best + 10, count, 2, "glyphs of characters");
            for (int i = 0; each is not null && i < count && first + i < 0xFFFF; i++)
                if (table.U16(best + 10 + 2L * i) is > 0 and var glyph && glyph < numGlyphs) each[first + i] = glyph;
            return each is null ? null : new CharacterMap(false, [], each);
        }

        // Format 4: four lists of the same length, one entry in each for a range of characters.
        int segmentsTimesTwo = table.U16(best + 6);
        long endCodes = best + 14, startCodes = endCodes + segmentsTimesTwo + 2, deltas = startCodes + segmentsTimesTwo, rangeOffsets = deltas + segmentsTimesTwo;
        table.Holds(endCodes, 4L * segmentsTimesTwo + 2, 1, "bytes of character ranges");
        for (int s = 0; s + 2 <= segmentsTimesTwo; s += 2)
        {
            int end = table.U16(endCodes + s), start = table.U16(startCodes + s), delta = table.S16(deltas + s), rangeOffset = table.U16(rangeOffsets + s);
            if (start > end) continue;
            characters += end - start + 1;
            if (characters > MostCharacters) throw TooManyCharacters(table);
            if (each is null) continue;
            for (int c = start; c <= end && c != 0xFFFF; c++)
            {
                int glyph;
                if (rangeOffset == 0) glyph = (c + delta) & 0xFFFF;
                else
                {
                    // The glyph is in a list after the ranges. Fonts are known whose list runs past the end
                    // that their table gives, so it is read wherever it lies in the file; a character whose
                    // entry lies outside the file has no glyph.
                    long entry = at + rangeOffsets + s + rangeOffset + (c - start) * 2L;
                    if (entry + 2 > data.Length) continue;
                    glyph = BinaryPrimitives.ReadUInt16BigEndian(data[(int)entry..]);
                    if (glyph != 0) glyph = (glyph + delta) & 0xFFFF;
                }
                if (glyph != 0 && glyph < numGlyphs) each[c] = glyph;
            }
        }
        return each is null ? null : new CharacterMap(symbol, [], each);
    }

    /// <summary>
    /// Runs that share characters, or that are out of order, as runs that do not and are not: a character that
    /// several runs hold gets its glyph from the one that comes last in the file. (That is what reading the
    /// runs one after another into a table of characters gives, which is how the map was kept before.)
    /// </summary>
    /// <remarks>
    /// The work goes with the number of runs, not with the characters in them: the places where a run starts
    /// or has just ended are put in order, and between two such places every character is held by the same
    /// runs, of which the latest is found in a heap.
    /// </remarks>
    private static List<Run> Apart(List<Run> runs)
    {
        var byFirst = new List<Run>(runs);
        byFirst.Sort(static (a, b) => a.First != b.First ? a.First.CompareTo(b.First) : a.Order.CompareTo(b.Order));
        var edges = new List<int>(runs.Count * 2);
        foreach (var run in runs)
        {
            edges.Add(run.First);
            edges.Add(run.Last + 1);
        }
        edges.Sort();

        var open = new PriorityQueue<Run, int>();   // the run that comes last in the file is on top
        var apart = new List<Run>();
        int next = 0;
        for (int e = 0; e + 1 < edges.Count; e++)
        {
            int from = edges[e], to = edges[e + 1] - 1;
            if (from > to) continue;   // the same place twice
            while (next < byFirst.Count && byFirst[next].First <= from) open.Enqueue(byFirst[next], -byFirst[next++].Order);
            // A run that has ended is taken off when it comes to the top; until then it is in nobody's way.
            while (open.Count > 0 && open.Peek().Last < from) open.Dequeue();
            if (open.Count == 0) continue;
            var latest = open.Peek();
            // One run of the file that is not interrupted stays one run.
            if (apart.Count > 0 && apart[^1].Order == latest.Order && apart[^1].Last == from - 1) apart[^1] = apart[^1] with { Last = to };
            else apart.Add(new Run(from, to, latest.Glyph + (from - latest.First), latest.Order));
        }
        return apart;
    }

    private static PdfNotSupportedException TooManyCharacters(FontTable table) =>
        table.Damaged($"the ranges of its character map add up to more than {FontTable.Number(MostCharacters)} characters, which is every character there is.");
}

/// <summary>Checks the glyph index of a TrueType font, its 'loca' table: where the outline of each glyph lies.</summary>
internal static class GlyphIndex
{
    /// <summary>
    /// Checks that the outlines follow one another: every glyph ends at or after the place where it starts,
    /// and so where the next one starts. Glyphs then never share bytes. That is what bounds the cost of
    /// embedding the font: following the glyphs that a glyph is made of, and copying the glyphs that a
    /// document uses, reads and writes no more bytes than the font file has.
    /// </summary>
    /// <remarks>
    /// Where the last glyphs end is not checked against the length of the 'glyf' table: fonts are known whose
    /// table is said to be a few bytes shorter than its glyphs are. A glyph that would end outside the file
    /// is taken to be empty when the font is embedded.
    /// </remarks>
    /// <param name="loca">The bytes of the 'loca' table, or as many of them as there are entries.</param>
    /// <param name="numGlyphs">How many glyphs the font has. The table has one entry more.</param>
    /// <param name="longFormat">True for entries of four bytes; false for entries of two, which count in pairs of bytes.</param>
    /// <exception cref="PdfNotSupportedException">The index is damaged.</exception>
    public static void Check(ReadOnlySpan<byte> loca, int numGlyphs, bool longFormat)
    {
        var table = new FontTable(loca, "loca");
        table.Holds(0, numGlyphs + 1L, longFormat ? 4 : 2, "glyph positions");
        long previous = 0;
        for (int glyph = 0; glyph <= numGlyphs; glyph++)
        {
            long position = longFormat ? table.U32(glyph * 4L) : table.U16(glyph * 2L) * 2L;
            if (position < previous)
                throw table.Damaged($"glyph {FontTable.Number(glyph - 1)} starts at byte {FontTable.Number(previous)} of the outlines and ends at byte {FontTable.Number(position)}, before it starts.");
            previous = position;
        }
    }
}
