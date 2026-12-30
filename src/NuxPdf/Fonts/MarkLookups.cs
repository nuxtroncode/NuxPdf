using System.Buffers.Binary;
using System.Text;

namespace NuxPdf.Fonts;

/// <summary>
/// What a font says of a letter with its marks (NUXPDF-279): the feature "ccmp" of its table GSUB, which gives the glyphs that fit one another, such as
/// an i without its dot beneath an accent, and "mark" and "mkmk" of GPOS, which say where a mark stands (OpenType 1.9.1). One letter with its marks is looked at, never a line.
/// </summary>
/// <remarks>
/// The tables come from outside. What cannot be read counts as not there, and nothing is read outside of the three tables. A small table can point at one part of itself many
/// thousand times over: so what one letter may cost is bounded by <see cref="MostSteps"/>, and what a script may cost to begin with by <see cref="MostToBegin"/>.
/// </remarks>
internal sealed class MarkLookups
{
    /// <summary>One glyph of a letter with its marks.</summary>
    internal struct One
    {
        public int Glyph;
        /// <summary>The characters that it is drawn for: from the first to the last one, by their numbers.</summary>
        public int From, To;
        /// <summary>Whether it is a mark, as the font says, or else as the character is.</summary>
        public bool Mark;
        /// <summary>For a mark: whether the font said where it stands.</summary>
        public bool Placed;
        /// <summary>For a mark that the font placed at another mark: which one, by its place in the list, or 0.</summary>
        public int On;
        /// <summary>How far its origin is from that of the letter, in units of the font.</summary>
        public int X, Y;
    }

    /// <summary>How much may be looked at for one letter. Real fonts take some hundreds of steps.</summary>
    internal const int MostSteps = 20_000;
    /// <summary>How much may be looked at to find the lookups of a script.</summary>
    private const int MostToBegin = 200_000;
    // What it counts for when a lookup points outside the tables: finding that out takes as long as many steps.
    private const int StepsOfAFault = 1000;
    /// <summary>The most glyphs that a letter with its marks may become.</summary>
    internal const int MostGlyphs = 64;
    // How deep lookups may ask for others.
    private const int MostDeep = 5;

    private const uint Ccmp = 0x63636D70, Mark = 0x6D61726B, Mkmk = 0x6D6B6D6B, Default = 0x44464C54;

    private readonly byte[] _d;
    private readonly int _gpos, _gsub, _gdef;
    private readonly (int From, int To)[] _tables;
    private readonly FontVariations? _weight;
    // For each script that was asked for, the lookups of the features, in the order of the table, which is the one they count in.
    private readonly System.Collections.Concurrent.ConcurrentDictionary<uint, (int[] Shapes, int[] Places)> _scripts = new();

    /// <param name="data">The font file.</param>
    /// <param name="gpos">Where the table GPOS begins in it, and its length, or 0 for none; and so on.</param>
    /// <param name="gsub">The table GSUB.</param>
    /// <param name="gdef">The table GDEF.</param>
    /// <param name="weight">What the weight that the font is drawn in changes, or null.</param>
    public MarkLookups(byte[] data, (int Offset, int Length) gpos, (int Offset, int Length) gsub, (int Offset, int Length) gdef, FontVariations? weight)
    {
        (_d, _gpos, _gsub, _gdef, _weight) = (data, gpos.Offset, gsub.Offset, gdef.Offset, weight);
        _tables = [.. new[] { gpos, gsub, gdef }.Where(static table => table.Length > 0).Select(static table => (table.Offset, table.Offset + table.Length))];
    }

    private (int[] Shapes, int[] Places) Of(uint script) => _scripts.GetOrAdd(script, wanted => (Lookups(_gsub, wanted, Ccmp, Ccmp), Lookups(_gpos, wanted, Mark, Mkmk)));

    /// <summary>The lookups of two features that a table has for a script, or else for the scripts that it does not name.</summary>
    private int[] Lookups(int table, uint script, uint feature, uint other)
    {
        if (table == 0) return [];
        int steps = 0;
        try
        {
            int scripts = table + U16(table + 4), features = table + U16(table + 6), lookups = table + U16(table + 8);
            var found = new SortedSet<int>();
            foreach (uint wanted in (ReadOnlySpan<uint>)[script, Default])
                for (int i = 0; i < U16(scripts); i++)
                {
                    if (Count(U32(scripts + 2 + 6 * i)) != wanted) continue;
                    int at = scripts + U16(scripts + 6 + 6 * i);
                    if (U16(at) == 0) continue;
                    int language = at + U16(at);
                    for (int k = 0; k < U16(language + 4); k++)
                    {
                        int record = features + 2 + 6 * U16(language + 6 + 2 * k);
                        if (Count(U32(record)) is var tag && tag != feature && tag != other) continue;
                        int one = features + U16(record + 4);
                        for (int n = 0; n < U16(one + 2); n++) if (Count((uint)U16(one + 4 + 2 * n)) is var lookup && lookup < U16(lookups)) found.Add((int)lookup);
                    }
                    return [.. found];
                }
        }
        catch (ArgumentOutOfRangeException) { }
        return [];

        uint Count(uint value) => ++steps > MostToBegin ? throw new ArgumentOutOfRangeException(nameof(table)) : value;
    }

    /// <summary>The glyphs for a letter with its marks as the font wants them, and where. <paramref name="advance"/> gives the width of a glyph.</summary>
    /// <param name="script">The script of the letter, as OpenType names it.</param>
    /// <param name="given">The letter and its marks, each with its glyph and its character.</param>
    /// <param name="shapes">Whether the font may take other glyphs than these.</param>
    /// <param name="advance">The width of a glyph, for one that is no mark: the next begins behind it. Null where all of them are of one letter.</param>
    public List<One> Of(uint script, ReadOnlySpan<One> given, bool shapes, Func<int, int>? advance)
    {
        var (substitutions, places) = Of(script);
        var run = new Run(this, [.. given]);
        if (given.Length > MostGlyphs) return run.All;
        for (int i = 0; i < run.All.Count; i++) run.Classify(i);
        if (shapes) run.Apply(substitutions, _gsub, 7);
        for (int i = 0, pen = 0; advance is not null && i < run.All.Count; i++)
        {
            var one = run.All[i];
            one.X = pen;
            run.All[i] = one;
            if (!one.Mark) pen += advance(one.Glyph);
        }
        run.Apply(places, _gpos, 9);
        return run.All;
    }

    /// <summary>Every lookup of the table GPOS that places a mark at a letter, whatever it is for: some fonts say it only for a mark beside certain others.</summary>
    public void PlaceTheRest(List<One> glyphs)
    {
        var run = new Run(this, glyphs);
        for (int at = 1; at < glyphs.Count && glyphs.Count <= MostGlyphs; at++) run.Any(_gpos, 9, at, all => all[at].Placed);
    }

    /// <summary>The glyph that the font draws for two glyphs together, in any script, or -1.</summary>
    public int Together(int first, int second)
    {
        var run = new Run(this, [new() { Glyph = first }, new() { Glyph = second, Mark = true }]);
        run.Any(_gsub, 7, 0, static all => all.Count == 1);
        return run.All.Count == 1 ? run.All[0].Glyph : -1;
    }

    /// <summary>The work on one letter.</summary>
    private sealed class Run(MarkLookups of, List<One> all)
    {
        public readonly List<One> All = all;
        private int _steps;

        /// <summary>Takes one lookup after the other over all glyphs. <paramref name="extension"/> is the kind of lookup that stands for another one farther away.</summary>
        public void Apply(int[] lookups, int table, int extension)
        {
            foreach (int index in lookups)
            {
                if (_steps > MostSteps) return;
                try
                {
                    for (int at = 0; at < All.Count;) at = Math.Max(at + 1, Lookup(index, table, extension, at, 0));
                }
                catch (ArgumentOutOfRangeException) { _steps += StepsOfAFault; }
            }
        }

        /// <summary>Takes every lookup of kind 4 of a table at one glyph, whatever it is for, until it is <paramref name="done"/>. (4 is a mark at a letter in GPOS, and one glyph for several in GSUB.)</summary>
        public void Any(int table, int extension, int at, Func<List<One>, bool> done)
        {
            if (table == 0) return;
            try
            {
                int lookups = table + U16(table + 8);
                for (int index = 0; index < U16(lookups) && !done(All); index++)
                {
                    int lookup = lookups + U16(lookups + 2 + 2 * index), type = U16(lookup);
                    if (type == extension && U16(lookup + 4) > 0) type = U16(lookup + U16(lookup + 6) + 2);
                    if (type == 4) Lookup(index, table, extension, at, 0);
                }
            }
            catch (ArgumentOutOfRangeException) { }
        }

        public void Classify(int at)
        {
            var one = All[at];
            if (of._gdef != 0)
                try
                {
                    if (U16(of._gdef + 4) is > 0 and var classes && ClassOf(of._gdef + classes, one.Glyph) is > 0 and var known) one.Mark |= known == 3;
                }
                catch (ArgumentOutOfRangeException) { }
            All[at] = one;
        }

        private int U16(int o) { if (++_steps > MostSteps) throw new ArgumentOutOfRangeException(nameof(o)); return of.U16(o); }

        /// <summary>One lookup at one glyph. Gives where to go on, or -1 where it says nothing of it.</summary>
        public int Lookup(int index, int table, int extension, int at, int depth)
        {
            int lookups = table + U16(table + 8);
            if (index >= U16(lookups) || depth > MostDeep) return -1;
            int lookup = lookups + U16(lookups + 2 + 2 * index), flags = U16(lookup + 2), count = U16(lookup + 4);
            var skip = new Skipped(flags, (flags & 0x10) != 0 ? U16(lookup + 6 + 2 * count) : -1);
            if (at >= All.Count || IsSkipped(at, skip)) return -1;
            for (int k = 0; k < count; k++)
            {
                int type = U16(lookup), t = lookup + U16(lookup + 6 + 2 * k);
                if (type == extension) (type, t) = (U16(t + 2), t + (int)of.U32(t + 4));
                int next = extension == 7
                    ? type switch
                    {
                        1 => Another(t, at),
                        2 => Several(t, at),
                        4 => Together(t, at, skip),
                        5 or 6 => Beside(t, at, skip, type == 6, table, extension, depth),
                        _ => -1,
                    }
                    : type switch
                    {
                        1 => Move(t, at),
                        4 or 5 or 6 => Place(t, at, type, skip),
                        7 or 8 => Beside(t, at, skip, type == 8, table, extension, depth),
                        _ => -1,
                    };
                if (next >= 0) return next;
            }
            return -1;
        }

        // ---- which glyphs a lookup passes over --------------------------------------------------

        private readonly record struct Skipped(int Flags, int Set);

        private bool IsSkipped(int at, Skipped skip)
        {
            if ((skip.Flags & 0xFF1E) == 0) return false;
            var one = All[at];
            if (!one.Mark) return (skip.Flags & 2) != 0;
            if ((skip.Flags & 8) != 0) return true;
            if (of._gdef == 0) return false;
            if (skip.Set >= 0)
            {
                if (U16(of._gdef + 2) < 2 || U16(of._gdef + 12) is not (> 0 and var sets)) return false;
                sets += of._gdef;
                return skip.Set >= U16(sets + 2) || Coverage(sets + (int)of.U32(sets + 4 + 4 * skip.Set), one.Glyph) < 0;
            }
            return skip.Flags >> 8 is > 0 and var wanted && (U16(of._gdef + 10) is not (> 0 and var classes) || ClassOf(of._gdef + classes, one.Glyph) != wanted);
        }

        private int Next(int at, int way, Skipped skip)
        {
            do at += way; while (at >= 0 && at < All.Count && IsSkipped(at, skip));
            return at >= 0 && at < All.Count ? at : -1;
        }

        // ---- other glyphs -----------------------------------------------------------------------

        private int Another(int t, int at)
        {
            if (Coverage(t + U16(t + 2), All[at].Glyph) is not (>= 0 and var one)) return -1;
            if (U16(t) == 1) Set(at, All[at].Glyph + U16(t + 4) & 0xFFFF);
            else if (one < U16(t + 4)) Set(at, U16(t + 6 + 2 * one));
            else return -1;
            return at + 1;
        }

        private void Set(int at, int glyph)
        {
            All[at] = All[at] with { Glyph = glyph };
            Classify(at);
        }

        private int Several(int t, int at)
        {
            if (Coverage(t + U16(t + 2), All[at].Glyph) is not (>= 0 and var one) || one >= U16(t + 4)) return -1;
            int list = t + U16(t + 6 + 2 * one), count = U16(list);
            if (count == 0 || All.Count + count > MostGlyphs) return -1;
            var was = All[at];
            for (int i = 0; i < count; i++)
            {
                if (i > 0) All.Insert(at + i, was);
                Set(at + i, U16(list + 2 + 2 * i));
            }
            return at + count;
        }

        private int Together(int t, int at, Skipped skip)
        {
            if (Coverage(t + U16(t + 2), All[at].Glyph) is not (>= 0 and var one)) return -1;
            int set = t + U16(t + 6 + 2 * one);
            Span<int> found = stackalloc int[MostGlyphs];
            for (int n = 0; n < U16(set); n++)
            {
                int ligature = set + U16(set + 2 + 2 * n), count = U16(ligature + 2), last = at, k = 1;
                if (count is 0 or > MostGlyphs) continue;
                for (; k < count; k++)
                {
                    last = Next(last, 1, skip);
                    if (last < 0 || All[last].Glyph != U16(ligature + 2 + 2 * k)) break;
                    found[k] = last;
                }
                if (k < count) continue;
                var joined = All[at];
                for (k = count - 1; k > 0; k--)
                {
                    (joined.From, joined.To) = (Math.Min(joined.From, All[found[k]].From), Math.Max(joined.To, All[found[k]].To));
                    All.RemoveAt(found[k]);
                }
                All[at] = joined;
                Set(at, U16(ligature));
                return at + 1;
            }
            return -1;
        }

        // ---- lookups that count only beside certain glyphs --------------------------------------

        /// <summary>
        /// Whether certain glyphs stand here, and in the kinds that say so also before and after, and what is done then. The glyphs are listed one by one (format 1), by classes (2) or
        /// each as a list of those that may stand there (3).
        /// </summary>
        private int Beside(int t, int at, Skipped skip, bool chained, int table, int extension, int depth)
        {
            int format = U16(t);
            Span<int> found = stackalloc int[MostGlyphs];
            if (format == 3) return Rule(t + 2, (list, _, glyph) => Coverage(t + list, glyph) >= 0, found);
            if (format is not (1 or 2) || Coverage(t + U16(t + 2), All[at].Glyph) is not (>= 0 and var covered)) return -1;
            int before = 0, here = 0, after = 0, sets = t + 4;
            if (format == 2)
            {
                if (chained) (before, here, after) = (t + U16(t + 4), t + U16(t + 6), t + U16(t + 8));
                else here = t + U16(t + 4);
                sets = t + (chained ? 10 : 6);
                covered = ClassOf(here, All[at].Glyph);
            }
            if (covered >= U16(sets) || U16(sets + 2 + 2 * covered) is not (> 0 and var set)) return -1;
            set += t;
            for (int n = 0; n < U16(set); n++)
            {
                int next = Rule(set + U16(set + 2 + 2 * n),
                    (value, part, glyph) => value == (format == 1 ? glyph : ClassOf(part == 0 ? before : part == 1 ? here : after, glyph)), found);
                if (next >= 0) return next;
            }
            return -1;

            int Rule(int p, Func<int, int, int, bool> fits, Span<int> found)
            {
                // In formats 1 and 2 the first glyph is counted and not listed.
                int listed = format == 3 ? 0 : 1, input, records;
                if (chained)
                {
                    int count = U16(p);
                    for (int i = 0, k = at; i < count; i++) if ((k = Next(k, -1, skip)) < 0 || !fits(U16(p + 2 + 2 * i), 0, All[k].Glyph)) return -1;
                    p += 2 + 2 * count;
                    input = U16(p);
                    p += 2;
                    records = 0;
                }
                else
                {
                    input = U16(p);
                    records = U16(p + 2);
                    p += 4;
                }
                if (input is 0 or > MostGlyphs) return -1;
                int last = at;
                for (int i = 0; i < input; i++)
                {
                    if (i > 0 && (last = Next(last, 1, skip)) < 0) return -1;
                    if (i >= listed && !fits(U16(p + 2 * (i - listed)), 1, All[last].Glyph)) return -1;
                    found[i] = last;
                }
                p += 2 * (input - listed);
                if (chained)
                {
                    int count = U16(p);
                    for (int i = 0, k = last; i < count; i++) if ((k = Next(k, 1, skip)) < 0 || !fits(U16(p + 2 + 2 * i), 2, All[k].Glyph)) return -1;
                    p += 2 + 2 * count;
                    records = U16(p);
                    p += 2;
                }
                int end = last + 1;
                for (int i = 0; i < records; i++)
                {
                    int place = U16(p + 4 * i), were = All.Count;
                    if (place >= input) continue;
                    Lookup(U16(p + 4 * i + 2), table, extension, found[place], depth + 1);
                    int more = All.Count - were;
                    if (more == 0) continue;
                    end += more;
                    for (int k = place + 1; k < input; k++) found[k] = Math.Max(found[place], found[k] + more);
                }
                return Math.Max(end, at + 1);
            }
        }

        // ---- places -----------------------------------------------------------------------------

        private int Move(int t, int at)
        {
            if (Coverage(t + U16(t + 2), All[at].Glyph) is not (>= 0 and var one)) return -1;
            // The values that are there follow one another: X, Y, two that move no mark, and for each of them where the weight changes it.
            int format = U16(t + 4), value = t + 6 + (U16(t) == 2 ? 2 + one * 2 * System.Numerics.BitOperations.PopCount((uint)format) : 0);
            var moved = All[at];
            int change = value + 2 * System.Numerics.BitOperations.PopCount((uint)format & 0xF);
            if ((format & 1) != 0) { moved.X += of.S16(value); value += 2; }
            if ((format & 2) != 0) moved.Y += of.S16(value);
            if ((format & 0x10) != 0) { moved.X += Change(t, U16(change)); change += 2; }
            if ((format & 0x20) != 0) moved.Y += Change(t, U16(change));
            All[at] = moved;
            return at + 1;
        }

        /// <summary>A mark at its letter (4), at a letter that is several in one (5), of which the last counts, or at another mark (6).</summary>
        private int Place(int t, int at, int type, Skipped skip)
        {
            if (Coverage(t + U16(t + 2), All[at].Glyph) is not (>= 0 and var one)) return -1;
            int to = at - 1;
            if (type == 6) for (; to >= 0 && All[to].Mark; to--) { if (!IsSkipped(to, skip) && Coverage(t + U16(t + 4), All[to].Glyph) >= 0) break; }
            else while (to > 0 && All[to].Mark) to--;
            if (to < 0 || type == 6 && !All[to].Mark || Coverage(t + U16(t + 4), All[to].Glyph) is not (>= 0 and var other)) return -1;
            int classes = U16(t + 6), marks = t + U16(t + 8), others = t + U16(t + 10);
            int own = marks + U16(marks + 4 + 4 * one), kind = U16(marks + 2 + 4 * one);
            if (kind >= classes) return -1;
            if (type == 5)
            {
                others += U16(others + 2 + 2 * other);
                other = U16(others) - 1;
                if (other < 0) return -1;
            }
            int anchor = U16(others + 2 + 2 * (other * classes + kind));
            if (anchor == 0) return -1;
            var ((x, y), (dx, dy)) = (Anchor(others + anchor), Anchor(own));
            All[at] = All[at] with { X = All[to].X + x - dx, Y = All[to].Y + y - dy, Placed = true, On = type == 6 ? to : 0 };
            return at + 1;
        }

        private (int X, int Y) Anchor(int at) => U16(at) == 3
            ? (of.S16(at + 2) + Change(at, U16(at + 6)), of.S16(at + 4) + Change(at, U16(at + 8)))
            : (of.S16(at + 2), of.S16(at + 4));

        /// <summary>What the weight changes in a value.</summary>
        private int Change(int from, int offset) =>
            offset == 0 || of._weight is null || U16(from + offset + 4) != 0x8000 ? 0 : of._weight.Layout(U16(from + offset), U16(from + offset + 2));

        // ---- lists of glyphs --------------------------------------------------------------------

        private int Coverage(int at, int glyph)
        {
            int low = 0, high = U16(at + 2) - 1;
            bool ranges = U16(at) == 2;
            while (low <= high)
            {
                int middle = (low + high) / 2, entry = at + 4 + middle * (ranges ? 6 : 2);
                if (glyph < U16(entry)) high = middle - 1;
                else if (glyph > U16(ranges ? entry + 2 : entry)) low = middle + 1;
                else return ranges ? U16(entry + 4) + glyph - U16(entry) : middle;
            }
            return -1;
        }

        private int ClassOf(int at, int glyph)
        {
            if (at == 0) return 0;
            if (U16(at) == 1) return glyph - U16(at + 2) is >= 0 and var i && i < U16(at + 4) ? U16(at + 6 + 2 * i) : 0;
            int low = 0, high = U16(at + 2) - 1;
            while (low <= high)
            {
                int middle = (low + high) / 2, entry = at + 4 + 6 * middle;
                if (glyph < U16(entry)) high = middle - 1;
                else if (glyph > U16(entry + 2)) low = middle + 1;
                else return U16(entry + 4);
            }
            return 0;
        }
    }

    private int U16(int o) => BinaryPrimitives.ReadUInt16BigEndian(At(o, 2));
    private int S16(int o) => BinaryPrimitives.ReadInt16BigEndian(At(o, 2));
    private uint U32(int o) => BinaryPrimitives.ReadUInt32BigEndian(At(o, 4));

    private ReadOnlySpan<byte> At(int o, int length)
    {
        foreach (var (from, to) in _tables) if (o >= from && o <= to - length) return _d.AsSpan(o, length);
        throw new ArgumentOutOfRangeException(nameof(o));
    }
}
