using System.Buffers.Binary;

namespace NuxPdf.Fonts;

/// <summary>
/// The weight a font with all weights in one file is drawn in: what the variation tables of the file (fvar, avar, gvar, HVAR,
/// MVAR and the store in GDEF, OpenType 1.9.1) change in its outlines, widths, kerning and heights at that weight.
/// </summary>
/// <remarks>
/// It does not change after it is made, so a face can share it between threads. What reading one font's outlines may cost is
/// counted in a <see cref="Run"/>, one for each subset that is made.
/// </remarks>
internal sealed class FontVariations
{
    /// <summary>More axes than any font has. The weight of one glyph costs time with their number.</summary>
    internal const int MostAxes = 64;
    /// <summary>The most sets of changes that one value may be put together from. Real fonts have some tens.</summary>
    internal const int MostRegions = 4096;
    /// <summary>How deep glyphs that are made of others are followed for their box.</summary>
    private const int MostDepth = 16;

    private readonly byte[] _d;
    private readonly (int Offset, int Length) _gvar;
    private readonly int _glyphs, _axes;
    // What is spent on widths and on the boxes of single glyphs in the life of a face. Each is also the lock of its answers.
    private readonly Run _widthRun, _boxRun;
    private readonly HashSet<int> _widthNotRead = new();
    private readonly double[] _at;               // the place on each axis, -1 to 1
    private readonly double[] _shared;           // the shared peaks, one after the other
    private readonly bool _longOffsets;
    private readonly int _dataAt;
    private readonly DeltaStore? _widths, _layout;
    private readonly (int Offset, int Length)? _widthMap;
    private readonly Dictionary<string, int> _metrics = new();

    // gvarLength: how long the table gvar is in the file. Where a font is only checked, tables has the front of it alone.
    private FontVariations(byte[] d, IReadOnlyDictionary<string, (int Offset, int Length)> tables, int glyphs, double[] at, long gvarLength)
    {
        (_d, _glyphs, _at, _axes) = (d, glyphs, at, at.Length);
        (_widthRun, _boxRun) = (new Run(this), new Run(this));
        if (!tables.TryGetValue("gvar", out _gvar)) throw new PdfNotSupportedException("The font has axes and no 'gvar' table that says how its outlines change along them.");
        var t = Table("gvar", _gvar);
        if (t.U16(0) != 1) throw t.Damaged($"its version is {t.U16(0)}, and only version 1 is known.");
        if (t.U16(4) != _axes || t.U16(12) != glyphs) throw t.Damaged("it is made for another number of axes or glyphs than the font has.");
        int sharedCount = t.U16(6);
        long sharedAt = t.U32(8);
        t.Holds(sharedAt, sharedCount, 2 * _axes, "shared places");
        _shared = new double[sharedCount * _axes];
        for (int i = 0; i < _shared.Length; i++) _shared[i] = t.S16(sharedAt + 2 * i) / 16384.0;
        _longOffsets = (t.U16(14) & 1) != 0;
        long dataAt = t.U32(16), before = 0;
        t.Holds(20, glyphs + 1L, _longOffsets ? 4 : 2, "places of glyphs");
        // The parts follow one another, as the outlines do, so that no two glyphs share bytes.
        for (int g = 0; g <= glyphs; g++)
        {
            long place = _longOffsets ? t.U32(20 + 4L * g) : 2L * t.U16(20 + 2L * g);
            if (place < before || dataAt + place > gvarLength) throw t.Damaged($"what it has for glyph {FontTable.Number(g)} does not lie after what it has for the one before, or lies outside the table.");
            before = place;
        }
        _dataAt = (int)dataAt;

        if (tables.TryGetValue("HVAR", out var hvar))
        {
            var h = Table("HVAR", hvar);
            _widths = new DeltaStore(h, h.U32(4), at);
            if (h.U32(8) is > 0 and var map)
            {
                int format = h.U16(map) >> 8, entry = ((h.U16(map) >> 4) & 3) + 1;
                long count = format == 0 ? h.U16(map + 2) : h.U32(map + 2), first = map + (format == 0 ? 4 : 6);
                h.Holds(first, count, entry, "places of widths");
                _widthMap = (hvar.Offset + (int)first, (int)count);
                (_mapEntry, _mapBits) = (entry, (h.U16(map) & 15) + 1);
            }
        }
        if (tables.TryGetValue("MVAR", out var mvar))
        {
            var m = Table("MVAR", mvar);
            int size = m.U16(6), count = m.U16(8);
            if (count > 0)
            {
                if (size < 8) throw m.Damaged($"its records are {size} bytes long.");
                m.Holds(12, count, size, "values");
                var store = new DeltaStore(m, m.U16(10), at);
                for (int i = 0; i < count; i++)
                {
                    long r = 12 + (long)i * size;
                    // Only these are used.
                    string? tag = m.U32(r) switch { 0x68617363 => "hasc", 0x68647363 => "hdsc", 0x686C6770 => "hlgp", 0x63706874 => "cpht", _ => null };
                    if (tag is not null) _metrics[tag] = store.Rounded(Table("MVAR", mvar), m.U16(r + 4), m.U16(r + 6));
                }
            }
        }
        if (tables.TryGetValue("GDEF", out var gdef) && gdef.Length >= 18)
        {
            var g = Table("GDEF", gdef);
            if (g.U16(0) == 1 && g.U16(2) >= 3 && g.U32(14) is > 0 and var storeAt) _layout = new DeltaStore(g, storeAt, at);
            _gdef = gdef;
        }
        _hvar = tables.TryGetValue("HVAR", out var hv) ? hv : default;
    }

    private readonly (int Offset, int Length) _hvar, _gdef;
    private readonly int _mapEntry, _mapBits;

    private FontTable Table(string tag, (int Offset, int Length) table) => new(_d.AsSpan(table.Offset, table.Length), tag);

    // ---- choosing the place on the axes ---------------------------------------------------------------------------------

    /// <summary>What a font says of its axis of weight: the range, and the weight its stored outlines have.</summary>
    internal readonly record struct WeightAxis(double Least, double Stored, double Most)
    {
        /// <summary>400, or the nearest to it that the font has.</summary>
        public double Regular => Math.Clamp(400, Least, Most);
        /// <summary>700 or the nearest to it, where that is semi-bold (600) at least and heavier than regular; else null, and bold is imitated.</summary>
        public double? Bold => Math.Clamp(700, Least, Most) is >= 600 and var bold && bold > Regular ? bold : null;
    }

    /// <summary>The axis of weight in a table fvar, or null where there is none.</summary>
    internal static WeightAxis? WeightOf(FontTable fvar)
    {
        var (first, count, size) = Axes(fvar);
        for (int i = 0; i < count; i++)
            if (fvar.U32(first + (long)i * size) == 0x77676874) return AxisAt(fvar, first + (long)i * size);
        return null;
    }

    private static (int First, int Count, int Size) Axes(FontTable fvar)
    {
        if (fvar.U16(0) != 1) throw fvar.Damaged($"its version is {fvar.U16(0)}, and only version 1 is known.");
        int first = fvar.U16(4), count = fvar.U16(8), size = fvar.U16(10);
        if (count > MostAxes) throw fvar.Damaged($"it claims {FontTable.Number(count)} axes. A font of more than {MostAxes} is not read.");
        if (size < 20) throw fvar.Damaged($"its axes are {size} bytes long.");
        fvar.Holds(first, count, size, "axes");
        return (first, count, size);
    }

    private static WeightAxis AxisAt(FontTable fvar, long at)
    {
        double least = (int)fvar.U32(at + 4) / 65536.0, stored = (int)fvar.U32(at + 8) / 65536.0, most = (int)fvar.U32(at + 12) / 65536.0;
        if (least > stored || stored > most) throw fvar.Damaged("the default of an axis lies outside its range.");
        return new(least, stored, most);
    }

    /// <summary>What a font with an axis of weight is drawn with.</summary>
    /// <param name="Variations">What changes in the stored outlines, or null where they are used as they are.</param>
    /// <param name="PostScriptName">The name the font has for this weight, or null.</param>
    /// <param name="Weight">The weight that is drawn.</param>
    /// <param name="Bold">The weight of the bold face that the file has beside this one; null for none.</param>
    internal readonly record struct Drawn(FontVariations? Variations, string? PostScriptName, double Weight, double? Bold);

    /// <summary>
    /// Reads the regular or the bold weight of a font and checks what is read of the file for either: a font is registered and
    /// loaded by this, so that the two say the same of it. Null for a font without an axis of weight.
    /// </summary>
    /// <param name="d">The file, or the tables of <see cref="Tables"/> one after the other.</param>
    /// <param name="tables">Where the tables are in it.</param>
    /// <param name="glyphs">How many glyphs the font has.</param>
    /// <param name="bold">Whether the bold weight is asked for. The regular one is given where the font has none.</param>
    /// <param name="fileLength">How long the font file is.</param>
    /// <param name="gvarLength">How long the table gvar is in the file, where <paramref name="tables"/> has only the front of it.</param>
    /// <exception cref="PdfNotSupportedException">What the file has for its weights cannot be read. The message is the reason.</exception>
    internal static Drawn? Read(byte[] d, IReadOnlyDictionary<string, (int Offset, int Length)> tables, int glyphs, bool bold, long fileLength, long? gvarLength = null)
    {
        if (!tables.TryGetValue("fvar", out var fvar) || WeightOf(new FontTable(d.AsSpan(fvar.Offset, fvar.Length), "fvar")) is not { } axis) return null;
        long gvar = gvarLength ?? (tables.TryGetValue("gvar", out var table) ? table.Length : 0);
        long all = gvar + Tables.Sum(tag => tables.TryGetValue(tag, out var one) ? (long)one.Length : 0);
        if (all > fileLength) throw new PdfNotSupportedException($"Its tables for the weights lie on top of one another: they are {FontTable.Number(all)} bytes long, and the file has {FontTable.Number(fileLength)}.");
        double weight = bold && axis.Bold is { } heavy ? heavy : axis.Regular;
        var (variations, name) = At(d, tables, glyphs, weight, gvar);
        // The bold one is made when it is asked for, and must not fail then.
        if (variations is null && !bold && axis.Bold is { } later) _ = At(d, tables, glyphs, later, gvar);
        return new(variations, name, weight, bold ? null : axis.Bold);
    }

    /// <summary>The tables that are read whole for the weight of a font. Of gvar, a check reads <see cref="FrontOfGvar"/>.</summary>
    internal static readonly string[] Tables = ["fvar", "avar", "HVAR", "MVAR", "GDEF"];

    /// <summary>How much of a table gvar is read before a glyph is drawn: the shared places and where each glyph's part is. The header is 20 bytes long.</summary>
    internal static long FrontOfGvar(ReadOnlySpan<byte> header)
    {
        var t = new FontTable(header, "gvar");
        return Math.Max(t.U32(8) + 2L * t.U16(6) * t.U16(4), 20 + (t.U16(12) + 1L) * ((t.U16(14) & 1) != 0 ? 4 : 2));
    }

    /// <summary>
    /// What changes at a weight, and the name the font has for it. Null for <c>Variations</c> where that is the place of the
    /// stored outlines: they are then used as they are. The width is the normal one (100), and every other axis stays at its default.
    /// </summary>
    private static (FontVariations? Variations, string? PostScriptName) At(byte[] d, IReadOnlyDictionary<string, (int Offset, int Length)> tables, int glyphs, double weight, long gvarLength)
    {
        var table = tables["fvar"];
        var fvar = new FontTable(d.AsSpan(table.Offset, table.Length), "fvar");
        var (first, count, size) = Axes(fvar);
        var user = new double[count];
        var at = new double[count];
        for (int i = 0; i < count; i++)
        {
            long axis = first + (long)i * size;
            var (least, stored, most) = AxisAt(fvar, axis);
            double value = user[i] = Math.Clamp(fvar.U32(axis) switch { 0x77676874 => weight, 0x77647468 => 100, _ => stored }, least, most);
            at[i] = value < stored ? (value - stored) / (stored - least) : value > stored ? (value - stored) / (most - stored) : 0;
        }
        if (tables.TryGetValue("avar", out var avarAt)) Bend(new FontTable(d.AsSpan(avarAt.Offset, avarAt.Length), "avar"), at);
        for (int i = 0; i < count; i++) at[i] = Math.Round(at[i] * 16384) / 16384;
        string? name = null;
        // Damage there takes away the name, and not the weight.
        try { name = NameAt(d, tables, fvar, first + (long)count * size, user); }
        catch (PdfNotSupportedException) { }
        return (at.All(a => a == 0) ? null : new FontVariations(d, tables, glyphs, at, gvarLength), name);
    }

    /// <summary>The table avar: a map for each axis, straight between its points.</summary>
    private static void Bend(FontTable avar, double[] at)
    {
        if (avar.U16(0) != 1) throw avar.Damaged($"its version is {avar.U16(0)}, and only version 1 is known.");
        int axes = avar.U16(6);
        long p = 8;
        for (int i = 0; i < axes && i < at.Length; i++)
        {
            int points = avar.U16(p);
            avar.Holds(p + 2, points, 4, "points of an axis");
            for (int k = 1; k < points; k++)
            {
                double from = avar.S16(p + 2 + 4 * (k - 1)) / 16384.0, to = avar.S16(p + 2 + 4 * k) / 16384.0;
                if (at[i] < from || at[i] > to || to <= from) continue;
                double a = avar.S16(p + 4 + 4 * (k - 1)) / 16384.0, b = avar.S16(p + 4 + 4 * k) / 16384.0;
                at[i] = Math.Clamp(a + (b - a) * (at[i] - from) / (to - from), -1, 1);
                break;
            }
            p += 2 + 4L * points;
        }
    }

    /// <summary>The PostScript name the font gives the instance at a place, or null where it names none there.</summary>
    private static string? NameAt(byte[] d, IReadOnlyDictionary<string, (int Offset, int Length)> tables, FontTable fvar, long first, double[] user)
    {
        int count = fvar.U16(12), size = fvar.U16(14);
        if (size < 6 + 4 * user.Length || !tables.TryGetValue("name", out var at)) return null;   // no names in it
        fvar.Holds(first, count, size, "instances");
        for (int i = 0; i < count; i++)
        {
            long record = first + (long)i * size;
            bool here = true;
            for (int k = 0; k < user.Length && here; k++) here = (int)fvar.U32(record + 4 + 4 * k) / 65536.0 == user[k];
            if (!here) continue;
            int id = fvar.U16(record + 4 + 4 * user.Length);
            var names = new FontTable(d.AsSpan(at.Offset, at.Length), "name");
            int records = Math.Min((int)names.U16(2), FontFileReader.MostNameRecordsLookedAt), strings = names.U16(4);
            for (int r = 0; r < records; r++)
            {
                long n = 6 + 12L * r;
                if (names.U16(n + 6) != id || names.U16(n) != 3) continue;
                int length = names.U16(n + 8);
                if (length is 0 or > 126) return null;   // a PostScript name has 63 characters at the most
                var text = new char[length / 2];
                for (int c = 0; c < text.Length; c++) text[c] = (char)names.U16(strings + names.U16(n + 10) + 2 * c);
                return new string(text);
            }
            return null;
        }
        return null;
    }

    // ---- numbers --------------------------------------------------------------------------------------------------------

    /// <summary>How much a height changes: "hasc", "hdsc", "hlgp" or "cpht".</summary>
    public int Metric(string tag) => _metrics.GetValueOrDefault(tag);

    /// <summary>How much the kerning value with this place in the store of GDEF changes.</summary>
    public int Layout(int outer, int inner) => _layout is null ? 0 : _layout.Rounded(Table("GDEF", _gdef), outer, inner);

    /// <summary>How much wider a glyph is, from HVAR, or from the points of gvar where the font has no HVAR.</summary>
    public int Wider(int glyph, FontProgram program)
    {
        if (_widths is null)
        {
            // One count for all of them: each glyph is asked for once in the life of a face.
            lock (_widthRun)
            {
                try { return Vary(glyph, program, _widthRun).Wider; }
                catch (PdfNotSupportedException) { _widthNotRead.Add(glyph); return 0; }
                finally { _widthRun.Forget(); }   // the parts of a glyph that is made of others
            }
        }
        int outer = 0, inner = glyph;
        if (_widthMap is { Length: > 0 } map)
        {
            int at = map.Offset + Math.Min(glyph, map.Length - 1) * _mapEntry, entry = 0;
            for (int i = 0; i < _mapEntry; i++) entry = entry << 8 | _d[at + i];
            (outer, inner) = ((int)((uint)entry >> _mapBits), entry & (1 << _mapBits) - 1);
        }
        return _widths.Rounded(Table("HVAR", _hvar), outer, inner);
    }

    /// <summary>Whether a glyph keeps the width it is stored with, because the points its width goes by were damaged or cost too much.</summary>
    private bool KeepsItsWidth(int glyph)
    {
        if (_widths is not null) return false;
        lock (_widthRun) return _widthNotRead.Contains(glyph);
    }

    /// <summary>
    /// What a glyph lies in at the weight, or null where it stays as it is stored. All that are asked for in the life of a face
    /// count together, so the caller keeps the answer.
    /// </summary>
    public (int XMin, int YMin, int XMax, int YMax)? Box(int glyph, FontProgram program)
    {
        lock (_boxRun)
        {
            var box = _boxRun.Glyph(glyph, program)?.Box;
            _boxRun.Forget();
            return box;
        }
    }

    /// <summary>An item variation store: rows of changes, each column for one region of the axes.</summary>
    private sealed class DeltaStore
    {
        private readonly (long At, int Rows, int Words, bool Long, double[] Weights)[] _parts;

        public DeltaStore(FontTable t, long at, double[] place)
        {
            if (t.U16(at) != 1) throw t.Damaged($"the format of its changes is {t.U16(at)}, and only 1 is known.");
            long regions = at + t.U32(at + 2);
            int axes = t.U16(regions), regionCount = t.U16(regions + 2), parts = t.U16(at + 6);
            if (regionCount > 0 && axes != place.Length) throw t.Damaged("it is made for another number of axes than the font has.");
            t.Holds(regions + 4, regionCount, 6 * Math.Max(1, axes), "regions");
            var weights = new double[regionCount];
            for (int r = 0; r < regionCount; r++)
            {
                double weight = 1;
                for (int a = 0; a < axes && weight != 0; a++)
                {
                    long p = regions + 4 + (r * (long)axes + a) * 6;
                    weight *= Share(place[a], t.S16(p) / 16384.0, t.S16(p + 2) / 16384.0, t.S16(p + 4) / 16384.0);
                }
                weights[r] = weight;
            }
            t.Holds(at + 8, parts, 4, "parts");
            _parts = new (long, int, int, bool, double[])[parts];
            long columnsLeft = t.Length;
            for (int i = 0; i < parts; i++)
            {
                long part = at + t.U32(at + 8 + 4 * i);
                int rows = t.U16(part), words = t.U16(part + 2) & 0x7FFF, columns = t.U16(part + 4);
                bool wide = (t.U16(part + 2) & 0x8000) != 0;
                if (columns > MostRegions || words > columns) throw t.Damaged($"a part claims {FontTable.Number(columns)} columns. At most {FontTable.Number(MostRegions)} are read.");
                if ((columnsLeft -= columns) < 0) throw t.Damaged("its parts lie on top of one another.");
                t.Holds(part + 6, columns, 2, "columns");
                var mine = new double[columns];
                for (int c = 0; c < columns; c++) mine[c] = t.U16(part + 6 + 2 * c) is var r && r < regionCount ? weights[r] : 0;
                t.Holds(part + 6 + 2 * columns, rows, (columns + words) * (wide ? 2 : 1), "rows");
                _parts[i] = (part + 6 + 2 * columns, rows, words, wide, mine);
            }
        }

        public int Rounded(FontTable t, int outer, int inner)
        {
            // A place outside the store stands for no change; 0xFFFF twice is how a font says so.
            if (outer >= _parts.Length || inner >= _parts[outer].Rows) return 0;
            var (at, _, words, wide, weights) = _parts[outer];
            long p = at + (long)inner * (weights.Length + words) * (wide ? 2 : 1);
            double sum = 0;
            for (int c = 0; c < weights.Length; c++)
            {
                int size = (c < words ? 2 : 1) * (wide ? 2 : 1);
                if (weights[c] != 0) sum += weights[c] * (size switch { 4 => (int)t.U32(p), 2 => t.S16(p), _ => t.S8(p) });
                p += size;
            }
            return Whole(sum);
        }
    }

    /// <summary>How much of a change counts at a place on one axis: all at its peak, none outside its start and end.</summary>
    private static double Share(double place, double start, double peak, double end)
    {
        if (start > peak || peak > end || (start < 0 && end > 0) || peak == 0 || place == peak) return 1;
        if (place <= start || place >= end) return 0;
        return place < peak ? (place - start) / (peak - start) : (end - place) / (end - peak);
    }

    private static int Whole(double value) => (int)Math.Floor(Math.Clamp(value, -32768, 32767) + 0.5);

    // ---- outlines -------------------------------------------------------------------------------------------------------

    /// <summary>One glyph at the weight: its bytes for the table glyf, its left bearing, and how much wider it is.</summary>
    internal readonly record struct Varied(byte[] Bytes, int Bearing, int Wider, (int XMin, int YMin, int XMax, int YMax) Box);

    /// <summary>
    /// The outlines that are made for one subset, or the widths or boxes of one face, and what they may cost. A file can say in a few bytes that thousands of points
    /// move, so its length alone bounds neither the time nor what is written. What goes beyond is left as it is stored.
    /// </summary>
    internal sealed class Run(FontVariations of)
    {
        /// <summary>How many points may be moved, each counted once for each set of changes. All of a Japanese font with 18,000 glyphs is about 2 million.</summary>
        internal const long MostPointsMoved = 20_000_000;
        private long _moves = MostPointsMoved;
        // A point takes 5 bytes at the most, and in real fonts 2 or more. (Not less than one glyph of many points.)
        private long _points = Math.Max(65536, of._d.Length);
        private readonly Dictionary<int, Varied?> _made = new();

        /// <summary>How many glyphs were left as they are stored, because what the font has for them is damaged or costs too much.</summary>
        public int Left { get; private set; }

        public void Moves(long points)
        {
            if ((_moves -= points) < 0) throw new PdfNotSupportedException("The font moves more points than are read.");
        }

        public void Writes(int points)
        {
            if ((_points -= points) < 0) throw new PdfNotSupportedException("The font has more points than are written.");
        }

        /// <summary>Lets go of the outlines that were made. What they cost stays counted.</summary>
        public void Forget() => _made.Clear();

        /// <summary>A glyph at the weight, or null where it stays as it is stored.</summary>
        public Varied? Glyph(int glyph, FontProgram program, int depth = 0)
        {
            if ((uint)glyph >= (uint)of._glyphs) return null;   // a part the font does not have
            if (_made.TryGetValue(glyph, out var known)) return known;
            _made[glyph] = null;   // for a glyph that is made of itself
            if (of.KeepsItsWidth(glyph)) { Left++; return null; }   // the stored width goes with the stored outline
            try { return _made[glyph] = of.Vary(glyph, program, this, depth); }
            catch (PdfNotSupportedException) { Left++; return null; }
        }
    }

    private Varied Vary(int glyph, FontProgram program, Run run, int depth = 0)
    {
        var (offset, length) = program.GlyphLocation(glyph);
        var g = new FontTable(_d.AsSpan(offset, length), "glyf");
        if (length == 0)
        {
            // A space has no outline, and still the four points its width goes by.
            var (nx, _) = Changes(glyph, 4, [0, 0, 0, 0], [0, 0, 0, 0], null, run);
            return new([], 0, Whole(nx[1] - nx[0]), default);
        }
        int contours = g.S16(0), storedLeft = g.S16(2) - program.Bearing(glyph);
        return contours >= 0 ? Simple(glyph, g, contours, storedLeft, run) : Composite(glyph, g, storedLeft, program, run, depth);
    }

    private Varied Simple(int glyph, FontTable g, int contours, int storedLeft, Run run)
    {
        var ends = new int[contours];
        int points = 0;
        for (int i = 0; i < contours; i++)
        {
            ends[i] = g.U16(10 + 2 * i);
            if (ends[i] < points) throw g.Damaged("the contours of a glyph are out of order.");
            points = ends[i] + 1;
        }
        run.Writes(points);
        long p = 10 + 2L * contours;
        p += 2 + g.U16(p);   // the instructions are for the stored outline, and are left out
        var flags = new byte[points];
        for (int i = 0; i < points;)
        {
            byte flag = g.U8(p++);
            int times = (flag & 8) != 0 ? g.U8(p++) + 1 : 1;
            for (; times > 0 && i < points; times--) flags[i++] = flag;
        }
        int[] x = new int[points + 4], y = new int[points + 4];
        for (int axis = 0; axis < 2; axis++)
        {
            var values = axis == 0 ? x : y;
            int isShort = axis == 0 ? 2 : 4, same = axis == 0 ? 16 : 32, value = 0;
            for (int i = 0; i < points; i++)
            {
                if ((flags[i] & isShort) != 0) value += (flags[i] & same) != 0 ? g.U8(p++) : -g.U8(p++);
                else if ((flags[i] & same) == 0) { value += g.S16(p); p += 2; }
                values[i] = value;
            }
        }
        var (dx, dy) = Changes(glyph, points + 4, x, y, ends, run);
        int minX = 0, minY = 0, maxX = 0, maxY = 0;
        for (int i = 0; i < points; i++)
        {
            // Two neighbors stay within what the format can say of their distance.
            x[i] = Math.Clamp(Whole(x[i] + dx[i]), -16384, 16383);
            y[i] = Math.Clamp(Whole(y[i] + dy[i]), -16384, 16383);
            if (i == 0) (minX, minY, maxX, maxY) = (x[0], y[0], x[0], y[0]);
            else (minX, minY, maxX, maxY) = (Math.Min(minX, x[i]), Math.Min(minY, y[i]), Math.Max(maxX, x[i]), Math.Max(maxY, y[i]));
        }

        var made = new List<byte>(12 + 2 * contours + 4 * points);
        Add(made, contours); Add(made, minX); Add(made, minY); Add(made, maxX); Add(made, maxY);
        foreach (int end in ends) Add(made, end);
        Add(made, 0);
        List<byte> xs = new(2 * points), ys = new(2 * points);
        int beforeX = 0, beforeY = 0, repeats = 0;
        byte last = 0;
        for (int i = 0; i < points; i++)
        {
            byte flag = (byte)(flags[i] & 0x41);   // on the curve, and that contours overlap
            flag |= Step(xs, x[i] - beforeX, 2, 16);
            flag |= Step(ys, y[i] - beforeY, 4, 32);
            (beforeX, beforeY) = (x[i], y[i]);
            if (i > 0 && flag == last && repeats < 255)
            {
                if (repeats++ == 0) { made[^1] |= 8; made.Add(1); }
                else made[^1]++;
                continue;
            }
            made.Add(flag);
            (last, repeats) = (flag, 0);
        }
        made.AddRange(xs);
        made.AddRange(ys);
        return new(made.ToArray(), minX - Whole(storedLeft + dx[points]), Whole(dx[points + 1] - dx[points]), (minX, minY, maxX, maxY));

        static byte Step(List<byte> to, int by, int isShort, int same)
        {
            if (by == 0) return (byte)same;
            if (by is >= -255 and <= 255) { to.Add((byte)Math.Abs(by)); return (byte)(isShort | (by > 0 ? same : 0)); }
            Add(to, by);
            return 0;
        }
    }

    private static void Add(List<byte> to, int number) { to.Add((byte)(number >> 8)); to.Add((byte)number); }

    private Varied Composite(int glyph, FontTable g, int storedLeft, FontProgram program, Run run, int depth)
    {
        var parts = new List<(int Flags, int Glyph, int X, int Y, long Scale, int ScaleLength)>();
        for (long p = 10; ;)
        {
            int flags = g.U16(p), part = g.U16(p + 2), a, b;
            p += 4;
            bool places = (flags & 2) != 0;
            if ((flags & 1) != 0) { (a, b) = places ? ((int)g.S16(p), (int)g.S16(p + 2)) : (g.U16(p), g.U16(p + 2)); p += 4; }
            else { (a, b) = places ? ((int)g.S8(p), (int)g.S8(p + 1)) : (g.U8(p), g.U8(p + 1)); p += 2; }
            int scale = (flags & 8) != 0 ? 2 : (flags & 0x40) != 0 ? 4 : (flags & 0x80) != 0 ? 8 : 0;
            parts.Add((flags, part, a, b, p, scale));
            p += scale;
            if ((flags & 0x20) == 0) break;
        }
        int n = parts.Count;
        var (dx, dy) = Changes(glyph, n + 4, new int[n + 4], new int[n + 4], null, run);
        (int XMin, int YMin, int XMax, int YMax)? box = null;
        var made = new List<byte>(g.Length + 2 * n);
        for (int i = 0; i < 5; i++) Add(made, i == 0 ? -1 : 0);
        for (int i = 0; i < n; i++)
        {
            var (flags, part, a, b, scaleAt, scaleLength) = parts[i];
            bool places = (flags & 2) != 0;
            if (places) (a, b) = (Whole(a + dx[i]), Whole(b + dy[i]));
            bool words = places ? a is < -128 or > 127 || b is < -128 or > 127 : (flags & 1) != 0;
            Add(made, flags & ~0x101 | (words ? 1 : 0));   // no instructions
            Add(made, part);
            if (words) { Add(made, a); Add(made, b); }
            else { made.Add((byte)a); made.Add((byte)b); }
            for (int k = 0; k < scaleLength; k++) made.Add(g.U8(scaleAt + k));

            // The box: that of each part at its place.
            if (depth >= MostDepth || run.Glyph(part, program, depth + 1) is not { Bytes.Length: > 0 } of) continue;
            double xx = 1, xy = 0, yx = 0, yy = 1;
            if (scaleLength > 0) xx = yy = g.S16(scaleAt) / 16384.0;
            if (scaleLength == 4) yy = g.S16(scaleAt + 2) / 16384.0;
            if (scaleLength == 8) (xy, yx, yy) = (g.S16(scaleAt + 2) / 16384.0, g.S16(scaleAt + 4) / 16384.0, g.S16(scaleAt + 6) / 16384.0);
            foreach (int cx in (int[])[of.Box.XMin, of.Box.XMax])
                foreach (int cy in (int[])[of.Box.YMin, of.Box.YMax])
                {
                    int px = Whole(xx * cx + yx * cy + (places ? a : 0)), py = Whole(xy * cx + yy * cy + (places ? b : 0));
                    box = box is { } o ? (Math.Min(o.XMin, px), Math.Min(o.YMin, py), Math.Max(o.XMax, px), Math.Max(o.YMax, py)) : (px, py, px, py);
                }
        }
        var known = box ?? (g.S16(2), g.S16(4), g.S16(6), g.S16(8));
        var bytes = made.ToArray();
        BinaryPrimitives.WriteInt16BigEndian(bytes.AsSpan(2), (short)known.XMin);
        BinaryPrimitives.WriteInt16BigEndian(bytes.AsSpan(4), (short)known.YMin);
        BinaryPrimitives.WriteInt16BigEndian(bytes.AsSpan(6), (short)known.XMax);
        BinaryPrimitives.WriteInt16BigEndian(bytes.AsSpan(8), (short)known.YMax);
        return new(bytes, known.XMin - Whole(storedLeft + dx[n]), Whole(dx[n + 1] - dx[n]), known);
    }

    /// <summary>How far each point of a glyph moves, from its part of the table gvar.</summary>
    // ends: the last point of each contour, for the points between those the font names; null for a glyph made of others.
    private (double[] X, double[] Y) Changes(int glyph, int points, int[] x, int[] y, int[]? ends, Run run)
    {
        double[] sumX = new double[points], sumY = new double[points];
        var all = Table("gvar", _gvar);
        long from = _longOffsets ? all.U32(20 + 4L * glyph) : 2L * all.U16(20 + 2L * glyph), to = _longOffsets ? all.U32(24 + 4L * glyph) : 2L * all.U16(22 + 2L * glyph);
        if (from == to) return (sumX, sumY);
        var t = new FontTable(_d.AsSpan(_gvar.Offset + _dataAt + (int)from, (int)(to - from)), "gvar");
        int sets = t.U16(0) & 0xFFF;
        long header = 4, data = t.U16(2);
        int[]? shared = (t.U16(0) & 0x8000) != 0 ? Points(t, ref data) : null;
        int[]? deltaX = null, deltaY = null;
        double[]? moveX = null, moveY = null;
        bool[]? named = null;
        for (int s = 0; s < sets; s++)
        {
            int size = t.U16(header), index = t.U16(header + 2);
            header += 4;
            long peak = -1, middle = -1;
            if ((index & 0x8000) != 0) { peak = header; header += 2 * _axes; }
            if ((index & 0x4000) != 0) { middle = header; header += 4 * _axes; }
            int sharedPeak = (index & 0xFFF) * _axes;
            if (peak < 0 && sharedPeak + _axes > _shared.Length) throw t.Damaged("a glyph names a shared place that is not there.");
            double weight = 1;
            for (int a = 0; a < _axes && weight != 0; a++)
            {
                double top = peak >= 0 ? t.S16(peak + 2 * a) / 16384.0 : _shared[sharedPeak + a];
                weight *= middle >= 0 ? Share(_at[a], t.S16(middle + 2 * a) / 16384.0, top, t.S16(middle + 2 * (_axes + a)) / 16384.0)
                    : Share(_at[a], Math.Min(top, 0), top, Math.Max(top, 0));
            }
            long p = data;
            data += size;
            if (weight == 0) continue;
            run.Moves(points);
            int[]? which = (index & 0x2000) != 0 ? Points(t, ref p) : shared;
            int count = which?.Length ?? points;
            deltaX ??= new int[points];
            deltaY ??= new int[points];
            // More numbers than points: some are named twice.
            if (count > points) throw t.Damaged("a glyph moves more points than it has.");
            Deltas(t, ref p, deltaX.AsSpan(0, count));
            Deltas(t, ref p, deltaY.AsSpan(0, count));
            if (which is null)
            {
                for (int i = 0; i < points; i++) { sumX[i] += weight * deltaX[i]; sumY[i] += weight * deltaY[i]; }
                continue;
            }
            moveX ??= new double[points]; moveY ??= new double[points]; named ??= new bool[points];
            Array.Clear(moveX); Array.Clear(moveY); Array.Clear(named);
            for (int i = 0; i < count; i++)
                if (which[i] < points) (moveX[which[i]], moveY[which[i]], named[which[i]]) = (deltaX[i], deltaY[i], true);
            if (ends is not null) Between(ends, x, y, moveX, moveY, named);
            for (int i = 0; i < points; i++) { sumX[i] += weight * moveX[i]; sumY[i] += weight * moveY[i]; }
        }
        return (sumX, sumY);
    }

    /// <summary>Packed point numbers; null for all points of the glyph.</summary>
    private static int[]? Points(FontTable t, ref long p)
    {
        int count = t.U8(p++);
        if (count == 0) return null;
        if ((count & 0x80) != 0) count = (count & 0x7F) << 8 | t.U8(p++);
        t.Holds(p, count, 1, "points");
        var points = new int[count];
        int point = 0;
        for (int i = 0; i < count;)
        {
            int control = t.U8(p++), size = (control & 0x80) != 0 ? 2 : 1;
            for (int k = (control & 0x7F) + 1; k > 0 && i < count; k--, p += size) points[i++] = point += size == 2 ? t.U16(p) : t.U8(p);
        }
        return points;
    }

    private static void Deltas(FontTable t, ref long p, Span<int> to)
    {
        for (int i = 0; i < to.Length;)
        {
            int control = t.U8(p++), size = (control & 0xC0) switch { 0x80 => 0, 0x40 => 2, 0 => 1, _ => 4 };
            for (int k = (control & 0x3F) + 1; k > 0 && i < to.Length; k--, p += size) to[i++] = size switch { 0 => 0, 1 => t.S8(p), 2 => t.S16(p), _ => (int)t.U32(p) };
        }
    }

    /// <summary>The points of a contour that the font does not name move with the named ones before and after them (gvar, "Inferred deltas").</summary>
    private static void Between(int[] ends, int[] x, int[] y, double[] moveX, double[] moveY, bool[] named)
    {
        int start = 0;
        foreach (int end in ends)
        {
            int first = -1;
            for (int i = start; i <= end && first < 0; i++) if (named[i]) first = i;
            if (first >= 0)
            {
                int before = first;
                while (true)
                {
                    int after = before + 1;
                    while (after <= end && !named[after]) after++;
                    int next = after <= end ? after : first;
                    // Those after the last named one go on at the start of the contour.
                    for (int i = before + 1; i < after; i++) Move(i, before, next);
                    if (after > end)
                    {
                        for (int i = start; i < first; i++) Move(i, before, first);
                        break;
                    }
                    before = after;
                }
            }
            start = end + 1;
        }

        void Move(int i, int before, int after)
        {
            moveX[i] = Of(x[i], x[before], x[after], moveX[before], moveX[after]);
            moveY[i] = Of(y[i], y[before], y[after], moveY[before], moveY[after]);
        }

        static double Of(int at, int a, int b, double moveA, double moveB)
        {
            if (a == b) return moveA == moveB ? moveA : 0;
            if (a > b) (a, b, moveA, moveB) = (b, a, moveB, moveA);
            return at <= a ? moveA : at >= b ? moveB : moveA + (moveB - moveA) * (at - a) / (b - a);
        }
    }
}
