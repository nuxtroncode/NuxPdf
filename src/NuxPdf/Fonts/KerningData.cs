using System.Buffers.Binary;

namespace NuxPdf.Fonts;

/// <summary>Pair kerning read from a font's GPOS table (preferred) or its legacy kern table.</summary>
/// <remarks>
/// <para>
/// The tables are checked once, when the font is loaded: every list a table claims to hold has to lie
/// inside the table, and a font whose kerning does not is refused then. After that a pair is looked up in
/// the bytes of the font file themselves. Nothing is made as large as a count that the file gives, so a
/// font cannot claim its way to more memory than its file has bytes.
/// </para>
/// <para>
/// The lists of a GPOS table are searched the way the OpenType specification lays them out to be searched:
/// in halves, which takes them to be in ascending order.
/// </para>
/// </remarks>
internal sealed class KerningData
{
    /// <summary>
    /// One pair-adjustment subtable of a kerning lookup: where its parts are in the font file. Format 1 lists
    /// pairs of glyphs, a set of second glyphs for each first one; format 2 puts the glyphs into classes and
    /// has a value for each pair of classes.
    /// </summary>
    /// <param name="At">Where the subtable starts in the file.</param>
    /// <param name="Format">1 or 2.</param>
    /// <param name="Coverage">Where the list of first glyphs starts in the file.</param>
    /// <param name="First">Format 1: how many sets of pairs. Format 2: how many classes of first glyphs.</param>
    /// <param name="Second">Format 2: how many classes of second glyphs.</param>
    /// <param name="FirstClasses">Format 2: where the classes of the first glyphs start in the file.</param>
    /// <param name="SecondClasses">Format 2: where the classes of the second glyphs start in the file.</param>
    /// <param name="ValueSize">The bytes of the two values of one pair.</param>
    /// <param name="ChangeAt">Where in the first value the place of what the weight changes in it is; -1 for none.</param>
    /// <param name="AdvanceAt">Where in the first value the change of the advance width is.</param>
    private readonly record struct PairSubtable(int At, int Format, int Coverage, int First, int Second, int FirstClasses, int SecondClasses, int ValueSize, int AdvanceAt, int ChangeAt);

    private static readonly PairSubtable[][] NoLookups = [];

    /// <summary>
    /// The most pair subtables of a font, over all its lookups. A pair of letters is looked for in each, so this
    /// bounds what a letter of a text costs. A real font has a handful, or some tens.
    /// </summary>
    internal const int MostSubtables = 1024;

    private readonly byte[] _d;
    private readonly FontVariations? _weight;
    private readonly int _gposEnd;
    private readonly PairSubtable[][] _lookups = NoLookups;
    // The pairs of a legacy table in ascending order, the first glyph in the upper 16 bits, and the value of each. They
    // are searched in halves: a font can choose its pairs so that a hash table has all of them in one place.
    private readonly uint[] _legacyPairs = [];
    private readonly short[] _legacyValues = [];
    /// <summary>
    /// The pairs looked up last, each at the place its glyphs give. A pair takes the place of another that had it, so
    /// the face never holds more, whatever texts it measures: faces are shared between documents, and the built-in ones
    /// are there as long as the program. An ordinary text has one or two thousand different pairs.
    /// </summary>
    // Web applications render on many threads. An entry is one number that holds the pair and its value, and is read
    // and written whole, so a thread finds a pair with its own value or does not find it.
    private readonly long[] _cache = [];
    internal const int PairsKept = 1 << 14;

    public bool IsEmpty => _cache.Length == 0;

    /// <summary>Checks the kerning tables of a font and gets them ready for looking pairs up.</summary>
    /// <param name="data">The font file.</param>
    /// <param name="gpos">Where the GPOS table is in the file, if the font has one.</param>
    /// <param name="kern">Where the kern table is in the file, if the font has one. It is read only when GPOS has no kerning.</param>
    /// <param name="weight">What the weight the font is drawn in changes, or null.</param>
    /// <exception cref="PdfNotSupportedException">A kerning table is damaged.</exception>
    public KerningData(byte[] data, (int Offset, int Length)? gpos, (int Offset, int Length)? kern, FontVariations? weight = null)
    {
        _d = data;
        _weight = weight;
        _gposEnd = gpos is { } end ? end.Offset + end.Length : 0;
        if (gpos is { } g) _lookups = ReadGpos(data.AsSpan(g.Offset, g.Length), g.Offset);
        if (_lookups.Length == 0 && kern is { } k)
        {
            var pairs = new List<(uint Pair, short Value)>();
            ReadKern(data.AsSpan(k.Offset, k.Length), pairs);
            (_legacyPairs, _legacyValues) = InOrder(pairs);
        }
        if (_lookups.Length > 0 || _legacyPairs.Length > 0) _cache = new long[PairsKept];
    }

    /// <summary>The pairs in ascending order. Of a pair that the table has more than once, the last counts.</summary>
    private static (uint[] Pairs, short[] Values) InOrder(List<(uint Pair, short Value)> read)
    {
        // A place in the table takes less than 32 bits: no table has as many pairs.
        var order = new ulong[read.Count];
        for (int i = 0; i < order.Length; i++) order[i] = (ulong)read[i].Pair << 32 | (uint)i;
        Array.Sort(order);
        int count = 0;
        var pairs = new uint[order.Length];
        var values = new short[order.Length];
        foreach (ulong one in order)
        {
            var (pair, value) = read[(int)(uint)one];
            if (count == 0 || pairs[count - 1] != pair) count++;
            (pairs[count - 1], values[count - 1]) = (pair, value);
        }
        Array.Resize(ref pairs, count);
        Array.Resize(ref values, count);
        return (pairs, values);
    }

    /// <summary>Checks the GPOS table of a font as loading the font does, without keeping anything.</summary>
    /// <param name="gpos">The bytes of the table.</param>
    /// <returns>True when the table has kerning. The kern table of such a font is not read, and need not be checked.</returns>
    /// <exception cref="PdfNotSupportedException">The table is damaged.</exception>
    public static bool CheckGpos(ReadOnlySpan<byte> gpos) => ReadGpos(gpos, 0).Length > 0;

    /// <summary>Checks the kern table of a font as loading the font does, without keeping anything.</summary>
    /// <param name="kern">The bytes of the table.</param>
    /// <exception cref="PdfNotSupportedException">The table is damaged.</exception>
    public static void CheckKern(ReadOnlySpan<byte> kern) => ReadKern(kern, null);

    private ushort U16(int o) => BinaryPrimitives.ReadUInt16BigEndian(_d.AsSpan(o));
    private short S16(int o) => BinaryPrimitives.ReadInt16BigEndian(_d.AsSpan(o));

    /// <summary>Adjustment in font units to apply between two glyphs (negative pulls them together).</summary>
    public int Get(int left, int right)
    {
        long key = (long)left << 16 | (uint)right;
        if (_cache.Length == 0) return 0;
        ref long entry = ref _cache[(uint)key * 0x9E3779B1u >> 18];
        long cached = Volatile.Read(ref entry), pair = 1L << 32 | key; // no pair of glyphs has the number of an empty entry
        if (cached >> 16 == pair) return (short)cached;
        int total = 0;
        if (_legacyPairs.Length > 0 && Array.BinarySearch(_legacyPairs, (uint)key) is >= 0 and var at) total = _legacyValues[at];
        foreach (var lookup in _lookups)
        {
            // Within a lookup only the first subtable that covers the pair applies.
            foreach (var st in lookup)
            {
                int index = CoverageIndex(st.Coverage, left);
                if (index < 0) continue;
                if (st.Format == 1)
                {
                    if (index < st.First && PairValue(st, index, right) is { } pairValue) { total += pairValue; break; }
                    continue;
                }
                int c1 = ClassOf(st.FirstClasses, left), c2 = ClassOf(st.SecondClasses, right);
                if (c1 < st.First && c2 < st.Second) total += ValueAt(st, st.At + 16 + (c1 * st.Second + c2) * st.ValueSize, st.At);
                break;
            }
        }
        short result = (short)Math.Clamp(total, short.MinValue, short.MaxValue);
        Volatile.Write(ref entry, pair << 16 | (ushort)result);
        return result;
    }

    /// <summary>The place of a glyph in a coverage table, a sorted list of glyphs or of ranges of glyphs; -1 when it is not in it.</summary>
    private int CoverageIndex(int coverage, int glyph)
    {
        int format = U16(coverage), low = 0, high = U16(coverage + 2) - 1;
        if (format == 1)
        {
            while (low <= high)
            {
                int middle = (low + high) / 2, found = U16(coverage + 4 + middle * 2);
                if (found == glyph) return middle;
                if (found < glyph) low = middle + 1; else high = middle - 1;
            }
        }
        else if (format == 2)
        {
            while (low <= high)
            {
                int middle = (low + high) / 2, record = coverage + 4 + middle * 6;
                if (glyph < U16(record)) high = middle - 1;
                else if (glyph > U16(record + 2)) low = middle + 1;
                else return U16(record + 4) + glyph - U16(record);
            }
        }
        return -1;
    }

    /// <summary>The class a class-definition table puts a glyph in; 0 for a glyph it does not name.</summary>
    private int ClassOf(int classes, int glyph)
    {
        int format = U16(classes);
        if (format == 1)
        {
            int index = glyph - U16(classes + 2);
            return index >= 0 && index < U16(classes + 4) ? U16(classes + 6 + index * 2) : 0;
        }
        if (format == 2)
        {
            int low = 0, high = U16(classes + 2) - 1;
            while (low <= high)
            {
                int middle = (low + high) / 2, record = classes + 4 + middle * 6;
                if (glyph < U16(record)) high = middle - 1;
                else if (glyph > U16(record + 2)) low = middle + 1;
                else return U16(record + 4);
            }
        }
        return 0;
    }

    /// <summary>
    /// The value a format 1 subtable has for a pair: the second glyph is looked for in the set of the first
    /// one. Null when it is not there.
    /// </summary>
    private int? PairValue(in PairSubtable st, int set, int second)
    {
        int at = st.At + U16(st.At + 10 + set * 2), size = 2 + st.ValueSize;
        int low = 0, high = U16(at) - 1;
        while (low <= high)
        {
            int middle = (low + high) / 2, record = at + 2 + middle * size, found = U16(record);
            if (found == second) return ValueAt(st, record + 2, at);
            if (found < second) low = middle + 1; else high = middle - 1;
        }
        return null;
    }

    /// <summary>The change of the width in a value record, with what the weight of the font adds to it. Its place is counted from the set or the subtable the record is in.</summary>
    private int ValueAt(in PairSubtable st, int record, int parent)
    {
        int value = S16(record + st.AdvanceAt);
        if (_weight is null || st.ChangeAt < 0 || U16(record + st.ChangeAt) is not (> 0 and var place)) return value;
        int at = parent + place;
        return at + 6 > _gposEnd || U16(at + 4) != 0x8000 ? value : value + _weight.Layout(U16(at), U16(at + 2));
    }

    private static int ChangeOffset(int format) => (format & 0x40) == 0 ? -1 : 2 * System.Numerics.BitOperations.PopCount((uint)(format & 0x3F));
    private static int ValueSize(int format) => 2 * System.Numerics.BitOperations.PopCount((uint)format);
    private static int AdvanceOffset(int format) => 2 * System.Numerics.BitOperations.PopCount((uint)(format & 0x3));

    /// <summary>
    /// What reading a GPOS table may cost. A table can name one of its parts any number of times, and reading
    /// every part it names would then take time that has nothing to do with its size. Every entry that is
    /// followed takes one from this count. A table whose parts lie one after another has fewer entries than
    /// bytes, so only a table that names its parts over and over runs out, and it is refused.
    /// </summary>
    private sealed class Work(int tableLength)
    {
        private long _entriesLeft = tableLength;

        public void Followed(long entries)
        {
            _entriesLeft -= entries;
            if (_entriesLeft < 0)
                throw new PdfNotSupportedException($"The font's 'GPOS' table is damaged: its kerning names more parts than the table, which is {FontTable.Number(tableLength)} bytes long, has room for, so it names the same parts many times.");
        }
    }

    /// <summary>
    /// Checks the kerning of a GPOS table and lists its pair subtables, lookup by lookup. Positions in the
    /// result count from the start of the font file.
    /// </summary>
    /// <param name="bytes">The bytes of the table.</param>
    /// <param name="at">Where the table starts in the font file.</param>
    private static PairSubtable[][] ReadGpos(ReadOnlySpan<byte> bytes, int at)
    {
        // A table too short for its own header holds nothing; a font may carry one as a placeholder.
        if (bytes.Length < 10) return NoLookups;
        var table = new FontTable(bytes, "GPOS");
        var work = new Work(bytes.Length);

        int featureList = table.U16(6), lookupList = table.U16(8);
        var wanted = new SortedSet<int>();
        int featureCount = table.U16(featureList);
        table.Holds(featureList + 2, featureCount, 6, "features");
        for (int i = 0; i < featureCount; i++)
        {
            int record = featureList + 2 + i * 6;
            if (table.U32(record) != 0x6B65726E) continue; // 'kern'
            int feature = featureList + table.U16(record + 4);
            int n = table.U16(feature + 2);
            table.Holds(feature + 4, n, 2, "lookups of a feature");
            work.Followed(n);
            for (int k = 0; k < n; k++) wanted.Add(table.U16(feature + 4 + k * 2));
        }
        if (wanted.Count == 0) return NoLookups;

        int lookupCount = table.U16(lookupList);
        table.Holds(lookupList + 2, lookupCount, 2, "lookups");
        var lookups = new List<PairSubtable[]>();
        var subtables = new List<PairSubtable>();
        int kept = 0;
        foreach (int index in wanted)
        {
            if (index >= lookupCount) continue;
            int lookup = lookupList + table.U16(lookupList + 2 + index * 2);
            int type = table.U16(lookup), subCount = table.U16(lookup + 4);
            table.Holds(lookup + 6, subCount, 2, "subtables of a lookup");
            work.Followed(subCount);
            subtables.Clear();
            for (int s = 0; s < subCount; s++)
            {
                long sub = lookup + table.U16(lookup + 6 + s * 2);
                int subType = type;
                if (type == 9) // extension: the real subtable lives at a 32-bit offset
                {
                    subType = table.U16(sub + 2);
                    sub += table.U32(sub + 4);
                }
                if (subType == 2 && ReadPairPos(table, sub, at, work) is { } st)
                {
                    if (++kept > MostSubtables)
                        throw new PdfNotSupportedException($"The font's 'GPOS' table names more than {FontTable.Number(MostSubtables)} subtables of kerning pairs, and each would be searched for every pair of letters. A font may have {FontTable.Number(MostSubtables)}.");
                    subtables.Add(st);
                }
            }
            if (subtables.Count > 0) lookups.Add(subtables.ToArray());
        }
        return lookups.Count == 0 ? NoLookups : lookups.ToArray();
    }

    /// <summary>
    /// Checks one pair-adjustment subtable. Null for one that does not change the advance width, and for a
    /// format that is not known.
    /// </summary>
    private static PairSubtable? ReadPairPos(FontTable table, long sub, int tableAt, Work work)
    {
        int format = table.U16(sub), valueFormat1 = table.U16(sub + 4), valueFormat2 = table.U16(sub + 6);
        if ((valueFormat1 & 0x4) == 0) return null; // no horizontal advance adjustment for the first glyph
        long coverage = sub + table.U16(sub + 2);
        CheckCoverage(table, coverage);
        int valueSize = ValueSize(valueFormat1) + ValueSize(valueFormat2), advanceAt = AdvanceOffset(valueFormat1);
        if (format == 1)
        {
            int sets = table.U16(sub + 8);
            table.Holds(sub + 10, sets, 2, "sets of kerning pairs");
            work.Followed(sets);
            for (int i = 0; i < sets; i++)
            {
                long set = sub + table.U16(sub + 10 + i * 2);
                table.Holds(set + 2, table.U16(set), 2 + valueSize, "kerning pairs");
            }
            return new PairSubtable(tableAt + (int)sub, 1, tableAt + (int)coverage, sets, 0, 0, 0, valueSize, advanceAt, ChangeOffset(valueFormat1));
        }
        if (format == 2)
        {
            long firstClasses = sub + table.U16(sub + 8), secondClasses = sub + table.U16(sub + 10);
            CheckClasses(table, firstClasses);
            CheckClasses(table, secondClasses);
            int first = table.U16(sub + 12), second = table.U16(sub + 14);
            // The table holds a value for every class of first glyphs with every class of second ones. Two
            // counts of two bytes each can claim four thousand million of them.
            if (sub + 16 > table.Length || (long)first * second > (table.Length - (sub + 16)) / valueSize)
                throw table.Damaged($"a kerning subtable claims {FontTable.Number(first)} by {FontTable.Number(second)} classes of glyphs with {valueSize} bytes for each pair of classes, " +
                    $"{FontTable.Number((long)first * second * valueSize)} bytes, and the table is {FontTable.Number(table.Length)} bytes long.");
            return new PairSubtable(tableAt + (int)sub, 2, tableAt + (int)coverage, first, second, tableAt + (int)firstClasses, tableAt + (int)secondClasses, valueSize, advanceAt, ChangeOffset(valueFormat1));
        }
        return null;
    }

    /// <summary>Checks that a coverage table lies inside the font's table. One of a format that is not known covers no glyph.</summary>
    private static void CheckCoverage(FontTable table, long at)
    {
        int format = table.U16(at), count = table.U16(at + 2);
        if (format == 1) table.Holds(at + 4, count, 2, "covered glyphs");
        else if (format == 2) table.Holds(at + 4, count, 6, "ranges of covered glyphs");
    }

    /// <summary>
    /// Checks that a class-definition table lies inside the font's table. One of a format that is not known
    /// puts every glyph in class 0.
    /// </summary>
    private static void CheckClasses(FontTable table, long at)
    {
        int format = table.U16(at);
        if (format == 1) table.Holds(at + 6, table.U16(at + 4), 2, "glyph classes");
        else if (format == 2) table.Holds(at + 4, table.U16(at + 2), 6, "ranges of glyph classes");
    }

    /// <summary>
    /// Checks a legacy kern table and, when <paramref name="pairs"/> is given, adds its pairs. Only the common
    /// Windows-style table (version 0) with horizontal pairs is read.
    /// </summary>
    private static void ReadKern(ReadOnlySpan<byte> bytes, List<(uint Pair, short Value)>? pairs)
    {
        // A table too short for its own header holds nothing.
        if (bytes.Length < 4) return;
        var table = new FontTable(bytes, "kern");
        if (table.U16(0) != 0) return;
        int tables = table.U16(2);
        long p = 4;
        // A subtable gives its own length, and the next one starts after it. Subtables that are said to be
        // shorter than their pairs lie on top of one another, and the same pairs would be read once for each.
        // All of them together cannot hold more pairs than the table has room for.
        long pairsLeft = bytes.Length / 6;
        for (int t = 0; t < tables && p + 14 <= bytes.Length; t++)
        {
            int subLength = table.U16(p + 2), coverage = table.U16(p + 4);
            bool horizontal = (coverage & 1) != 0, crossStream = (coverage & 4) != 0;
            if (coverage >> 8 == 0 && horizontal && !crossStream)
            {
                // Fonts with many pairs are known to give a count their table has no room for; the pairs that are there are read.
                int count = (int)Math.Min(table.U16(p + 6), (bytes.Length - (p + 14)) / 6);
                pairsLeft -= count;
                if (pairsLeft < 0)
                    throw table.Damaged($"its subtables lie on top of one another: together they claim more kerning pairs than the table, which is {FontTable.Number(bytes.Length)} bytes long, has room for.");
                if (pairs is not null)
                    for (int i = 0; i < count; i++)
                    {
                        long record = p + 14 + i * 6;
                        pairs.Add(((uint)table.U16(record) << 16 | (uint)table.U16(record + 2), table.S16(record + 4)));
                    }
            }
            if (subLength == 0) break;
            p += subLength;
        }
    }
}
