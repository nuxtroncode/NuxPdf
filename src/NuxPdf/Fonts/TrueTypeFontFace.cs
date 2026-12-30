using System.Buffers.Binary;
using System.Text;
using NuxPdf.Objects;

namespace NuxPdf.Fonts;

/// <summary>A TrueType font that is embedded as a subset (CIDFontType2, Identity-H).</summary>
/// <remarks>
/// <para>
/// One face serves every document and thread that uses the font, so nothing a document does changes it. All
/// that is written after the constructor has run is what is worked out of the file the first time it is asked
/// for, the same for every thread: glyphs in the <see cref="CharacterMap"/>, kerned pairs in the
/// <see cref="KerningData"/>, the CIDs in the <see cref="CidCharset"/>, and the same font with the other
/// setting of <see cref="PdfFontFace.Kerning"/>. What a document adds to a font, the glyphs it uses, is kept
/// in that document's <see cref="Binding"/>.
/// </para>
/// <para>
/// The constructor checks everything of the file that is read later: the list of tables, the header tables,
/// the names, the character map, the glyph index, the kerning and the character identifiers. A file that
/// fails a check is refused there with <see cref="PdfNotSupportedException"/>. So a face that exists can be
/// measured with, drawn with and embedded without any of that throwing for a reason that lies in the file.
/// The outlines of the glyphs are not read: they are copied into the document as they are.
/// </para>
/// </remarks>
internal sealed partial class TrueTypeFontFace : PdfFontFace
{
    // The face's own copy of the file. It is only ever read.
    private readonly byte[] _data;
    private readonly Dictionary<string, (int Offset, int Length)> _tables = new();
    private readonly CharacterMap _cmap;
    private readonly int _unitsPerEm, _numGlyphs, _numHMetrics;
    private readonly bool _longGlyphIndex;
    private readonly short _ascender, _descender, _lineGap;
    private readonly short _xMin, _yMin, _xMax, _yMax;
    private readonly int _capHeight;
    private readonly double _italicAngle;
    private readonly bool _fixedPitch;
    private readonly string _psName, _familyName;
    private readonly bool _cff;
    private readonly bool _symbol;
    private readonly KerningData _kerning;
    // Null for a font whose glyphs a PDF names by their numbers, which every font but a CID-keyed one is.
    private readonly CidCharset? _charset;

    /// <param name="data">The font file. The face keeps this array, so the caller must not hold on to it.</param>
    /// <param name="faceIndex">Which font of a collection to load.</param>
    /// <param name="borrowed">Characters the file lacks, each with an outline of another font as a TrueType font has one. The file has a width for each of its glyphs then, and all characters have one width.</param>
    /// <param name="bold">For a font with all weights in one file: its bold one, and not its regular one.</param>
    /// <exception cref="PdfNotSupportedException">The file is not a font that can be used. The message is the reason.</exception>
    /// <exception cref="ArgumentOutOfRangeException">The file has no font of that index: a collection has the indexes from 0 on, a file of one font the index 0 only.</exception>
    public TrueTypeFontFace(byte[] data, int faceIndex = 0, IReadOnlyList<(int Character, byte[] Glyph)>? borrowed = null, bool bold = false)
    {
        _data = data;
        _faceIndex = faceIndex;
        _borrowed = borrowed ?? [];
        // The structure of the file is read by the code that reads it when a font is registered in a
        // PdfFontCollection, so that the two refuse the same files.
        var bytes = new FontBytes.InMemory(data);
        long fonts = FontFileReader.FontsOfCollection(bytes);
        long directory = 0;
        if (fonts >= 0)
        {
            if (faceIndex < 0 || faceIndex >= fonts) throw new ArgumentOutOfRangeException(nameof(faceIndex), faceIndex, string.Create(System.Globalization.CultureInfo.InvariantCulture,
                $"The collection contains {(fonts == 1 ? "one font" : $"{fonts} fonts")}, so {nameof(faceIndex)} is {(fonts == 1 ? "0" : $"0 to {fonts - 1}")}."));
            directory = U32(12 + 4 * faceIndex);
        }
        // A file of one font has the index 0 and no other. Asking for another is a mistake in the call, and
        // loading the one font all the same would hide it.
        else if (faceIndex != 0)
            throw new ArgumentOutOfRangeException(nameof(faceIndex), faceIndex, "The file holds one font, which has the index 0. Only a font collection (.ttc, .otc) has fonts with other indexes.");
        ulong fingerprint = 0;
        var font = FontFileReader.ReadStructure(bytes, directory, collection: fonts >= 0, ref fingerprint, listsSeen: null)!;
        _cff = font.Cff;
        // Every table lies inside the file, and the file is an array, so their places are whole numbers of 31 bits.
        foreach (var (tag, table) in font.Tables) _tables[tag] = ((int)table.Offset, (int)table.Length);
        _unitsPerEm = font.UnitsPerEm;
        _numHMetrics = font.NumHMetrics;
        _numGlyphs = font.NumGlyphs;
        _longGlyphIndex = font.LongGlyphIndex;

        int head = _tables["head"].Offset;
        _xMin = S16(head + 36); _yMin = S16(head + 38); _xMax = S16(head + 40); _yMax = S16(head + 42);
        int hhea = _tables["hhea"].Offset;
        _ascender = S16(hhea + 4); _descender = S16(hhea + 6); _lineGap = S16(hhea + 8);
        _capHeight = _ascender;
        // The height of capital letters is in the OS/2 table from its version 2 on, which is 96 bytes long.
        if (_tables.TryGetValue("OS/2", out var os2) && os2.Length >= 90 && U16(os2.Offset) >= 2) _capHeight = S16(os2.Offset + 88);
        if (_tables.TryGetValue("post", out var post) && post.Length >= 16)
        {
            _italicAngle = S16(post.Offset + 4) + U16(post.Offset + 6) / 65536.0;
            _fixedPitch = U32(post.Offset + 12) != 0;
        }

        var names = _tables.ContainsKey("name") ? FontFileReader.ReadNames(bytes, font.Tables["name"], ref fingerprint) : new FontFileReader.Names();
        // A PostScript name goes into the PDF as a name, so only the characters that can stand in one are kept.
        string postScript = AsPdfName(names.Best(6));
        // What cannot be read of the weights leaves the outlines as they are stored, and the document says so.
        try
        {
            if (FontVariations.Read(data, _tables, _numGlyphs, bold, data.Length) is { } drawn)
            {
                (_weight, _hasBold) = (drawn.Variations, drawn.Bold is not null);
                if (AsPdfName(drawn.PostScriptName) is { Length: > 0 } named) postScript = named;
                // The two weights are two fonts in a document, and need two names.
                else if (_weight is not null) postScript += string.Create(System.Globalization.CultureInfo.InvariantCulture, $"-wght{drawn.Weight:0}");
            }
        }
        catch (PdfNotSupportedException e) { _weightProblem = e.Message; }
        if (_weight is not null)
        {
            // MVAR has changes for the typographic heights of OS/2 only. They hold for those of hhea where the two are the same.
            if (_tables.TryGetValue("OS/2", out var typo) && typo.Length >= 74 && (S16(typo.Offset + 68), S16(typo.Offset + 70), S16(typo.Offset + 72)) == (_ascender, _descender, _lineGap))
                (_ascender, _descender, _lineGap) = ((short)(_ascender + _weight.Metric("hasc")), (short)(_descender + _weight.Metric("hdsc")), (short)(_lineGap + _weight.Metric("hlgp")));
            _capHeight += _weight.Metric("cpht");
            _widths = new int[_numGlyphs];
        }
        _psName = postScript.Length > 0 ? postScript : "EmbeddedFont";
        _familyName = names.Best(16) ?? names.Best(1) ?? _psName;

        var cmap = _tables["cmap"];
        _cmap = CharacterMap.Read(data, cmap.Offset, cmap.Length, _numGlyphs, keep: true)!;
        _symbol = _cmap.Symbol;
        if (!_cff)
        {
            var loca = _tables["loca"];
            GlyphIndex.Check(data.AsSpan(loca.Offset, loca.Length), _numGlyphs, _longGlyphIndex);
            _colored = _tables.ContainsKey("COLR") || _tables.ContainsKey("SVG ") || _tables.ContainsKey("sbix") || _tables.ContainsKey("CBDT");
        }
        else _charset = CidCharset.Read(bytes, font.Tables["CFF "], _numGlyphs);
        _kerning = new KerningData(_data, _tables.TryGetValue("GPOS", out var gpos) ? gpos : null, _tables.TryGetValue("kern", out var kern) ? kern : null, _weight);
        _hasAscii = true;
        for (int c = ' '; c < 0x7F && _hasAscii; c++) _hasAscii = GlyphFor(c) != 0;
    }

    private static string AsPdfName(string? name) => new((name ?? "").Where(c => c > 32 && c < 127 && "()<>[]{}/%".IndexOf(c) < 0).ToArray());

    private readonly int _faceIndex;
    // For a font with all weights in one file: what the weight it is drawn in changes; null where that is the one its outlines are stored in.
    private readonly FontVariations? _weight;
    private readonly bool _hasBold;
    private readonly string? _weightProblem;
    // The width of each glyph at the weight plus one, once it was asked for; 0 before.
    private readonly int[]? _widths;
    // The box of each glyph that was asked for at the weight: what that may cost is counted for the whole face.
    private readonly System.Collections.Concurrent.ConcurrentDictionary<int, (int XMin, int YMin, int XMax, int YMax)> _boxes = new();
    private PdfFontFace? _bold;

    internal override bool HasBoldInFile => _hasBold;
    internal override string? WeightProblem => _weightProblem;

    internal override PdfFontFace BoldInFile
    {
        get
        {
            if (!_hasBold) return this;
            if (Loaded is TrueTypeFontFace loaded && !ReferenceEquals(loaded, this)) return loaded.BoldInFile.WithKerning(Kerning);
            if (Volatile.Read(ref _bold) is { } made) return made;
            var mine = new TrueTypeFontFace(_data, _faceIndex, bold: true);
            return Interlocked.CompareExchange(ref _bold, mine, null) ?? mine;
        }
    }

    // Whether the font has a glyph for every printable ASCII character: a text of those alone lacks none.
    private readonly bool _hasAscii;

    private ushort U16(int o) => BinaryPrimitives.ReadUInt16BigEndian(_data.AsSpan(o));
    private short S16(int o) => BinaryPrimitives.ReadInt16BigEndian(_data.AsSpan(o));
    private uint U32(int o) => BinaryPrimitives.ReadUInt32BigEndian(_data.AsSpan(o));

    public override string Name => _psName;
    public override double Ascent => (double)_ascender / _unitsPerEm;
    internal override double CapHeight => (double)_capHeight / _unitsPerEm;
    public override double Descent => (double)-_descender / _unitsPerEm;
    public override double LineHeightFactor => Math.Max(1.0, (double)(_ascender - _descender + _lineGap) / _unitsPerEm);

    // Symbol fonts such as Wingdings map their glyphs at U+F000 plus the character code.
    internal int GlyphFor(int codePoint)
    {
        int glyph = GlyphInFile(codePoint);
        return _colored && IsOnlyInColor(glyph, codePoint) ? 0 : glyph;
    }

    private int GlyphInFile(int codePoint)
    {
        int glyph = _cmap.GlyphOf(codePoint);
        if (glyph == 0) for (int i = 0; i < _borrowed.Count; i++) if (_borrowed[i].Character == codePoint) return _numGlyphs + i;
        return glyph == 0 && _symbol && codePoint < 256 ? _cmap.GlyphOf(0xF000 + codePoint) : glyph;
    }

    // Empty for every font but the built-in Cousine. Their glyphs have the numbers after those of the file.
    private readonly IReadOnlyList<(int Character, byte[] Glyph)> _borrowed;
    internal override bool IsBorrowed(int codePoint) => _borrowed.Count > 0 && GlyphInFile(codePoint) >= _numGlyphs;

    internal override bool HasOnlyInColor(int codePoint) => _colored && IsOnlyInColor(GlyphInFile(codePoint), codePoint);

    // Whether the font has tables for glyphs in color, which are not read here. (False for outlines in CFF, where an empty one is not seen.)
    private readonly bool _colored;

    /// <summary>
    /// Whether a glyph has no outline though its character shows something: such a font has it as layers or a picture in color. It counts
    /// as missing then, so that another font or the box stands for it, with a warning, and not a blank.
    /// </summary>
    private bool IsOnlyInColor(int glyph, int codePoint) => glyph != 0 && GlyphLocation(glyph).Length == 0
        // The Braille pattern without dots, and the character that stands for an object in a text.
        && codePoint is not (0x2800 or 0xFFFC) && !IsNeverShown(codePoint)
        && System.Globalization.CharUnicodeInfo.GetUnicodeCategory(codePoint) is not (System.Globalization.UnicodeCategory.SpaceSeparator
            or System.Globalization.UnicodeCategory.LineSeparator or System.Globalization.UnicodeCategory.ParagraphSeparator
            or System.Globalization.UnicodeCategory.Control or System.Globalization.UnicodeCategory.Format);

    /// <summary>
    /// The code that stands for a glyph in the text of a PDF, in the widths and in the map to Unicode. It is the number of the
    /// glyph, but the character identifier of a glyph that has one: see <see cref="CidCharset"/>. Everything that is
    /// read from the font file, such as widths and kerning, goes by the glyph.
    /// </summary>
    internal int CodeOf(int gid) => _charset?.CidOf(gid) ?? gid;

    // The characters that share a glyph with another, once that was asked for. It is the same list on every thread.
    private int[]? _sharing;

    /// <summary>
    /// The code of a character whose glyph stands for another character in the document already, as the Cyrillic schwa has the
    /// glyph of the Latin one: a number after those of all glyphs, for which the document gets the glyph a second time. It
    /// depends on the font and the character alone, so that documents that are merged can still share the font. -1 where there is none:
    /// outlines in CFF are embedded as they are, and a font can have no more than 65,535 glyphs.
    /// </summary>
    private int SecondCodeOf(int codePoint)
    {
        if (_cff) return -1;
        if (Volatile.Read(ref _sharing) is not { } sharing) Volatile.Write(ref _sharing, sharing = _cmap.SharingAGlyph());
        int at = Array.BinarySearch(sharing, codePoint), code = _numGlyphs + _borrowed.Count + at;
        return at < 0 || code >= 0xFFFF ? -1 : code;
    }

    internal int GlyphAdvanceUnits(int gid)
    {
        if (gid >= _numGlyphs && _borrowed.Count > 0) gid = _cmap.GlyphOf('0');
        int hmtx = _tables["hmtx"].Offset;
        if (_widths is not null)
        {
            if ((uint)gid >= (uint)_widths.Length) return 0;
            int known = Volatile.Read(ref _widths[gid]);
            if (known == 0) Volatile.Write(ref _widths[gid], known = 1 + Math.Clamp(U16(hmtx + Math.Min(gid, _numHMetrics - 1) * 4) + _weight!.Wider(gid, Program), 0, 0xFFFF));
            return known - 1;
        }
        return U16(hmtx + Math.Min(gid, _numHMetrics - 1) * 4);
    }

    internal override double GetKerning(int leftCodePoint, int rightCodePoint)
    {
        if (!Kerning) return 0;
        return (double)KernUnits(GlyphFor(leftCodePoint), GlyphFor(rightCodePoint)) / _unitsPerEm;
    }

    private int KernUnits(int leftGlyph, int rightGlyph) => _kerning.IsEmpty ? 0 : _kerning.Get(leftGlyph, rightGlyph);

    internal override bool Has(int codePoint) => GlyphFor(codePoint) != 0;
    internal override bool HasAscii => _hasAscii;

    /// <summary>
    /// By the glyph's own place: one after the other from the left, a mark is on its letter only where its outline reaches
    /// back over it. The middle of the outline has to lie at least 0.15 of the font size before the place the letter ends
    /// at, about the middle of a narrow letter. Marks that belong at the right of a letter, or over two letters,
    /// are where they should be. Outlines in CFF are not read: there a mark is beside its letter when it has a width.
    /// </summary>
    internal override bool PlacesBeside(int mark)
    {
        int gid = GlyphFor(mark);
        if (gid == 0 || mark is 0x315 or 0x31A or 0x31B or 0x358 or (>= 0x35C and <= 0x362) or 0x1DCD or 0x1DFC or (>= 0xFE20 and <= 0xFE2F)) return false;
        if (_cff) return GlyphAdvanceUnits(gid) > 0;
        return BoxOf(gid) is { } box && box.XMin + box.XMax > -0.3 * _unitsPerEm;
    }

    internal override bool? MarkMeets(int letter, int mark)
    {
        int under = GlyphFor(letter), over = GlyphFor(mark);
        if (under == 0 || over == 0 || BoxOf(under) is not { } a || BoxOf(over) is not { } b) return null;
        int at = GlyphAdvanceUnits(under);
        return at + b.XMin < a.XMax && at + b.XMax > a.XMin && b.YMin < a.YMax && b.YMax > a.YMin;
    }

    /// <summary>What a glyph lies in, or null where it has no outline or one in CFF, which is not read.</summary>
    internal (int XMin, int YMin, int XMax, int YMax)? BoxOf(int gid)
    {
        if (_cff) return null;
        var (offset, length) = GlyphLocation(gid);
        if (length < 10) return null;
        return _weight is null ? Stored() : _boxes.GetOrAdd(gid, _ => _weight.Box(gid, Program) ?? Stored());

        (int, int, int, int) Stored() => (S16(offset + 2), S16(offset + 4), S16(offset + 6), S16(offset + 8));
    }

    public override double GetAdvance(int codePoint) => codePoint < 32 || codePoint is >= 0x300 and < 0x370 && TakesNoRoom(codePoint) ? 0 : (double)GlyphAdvanceUnits(GlyphFor(codePoint)) / _unitsPerEm;

    /// <summary>The width of a glyph as the font's /W writes it, in thousandths of the font size: to two decimals.</summary>
    private double WidthInFile(int gid) => Math.Round(GlyphAdvanceUnits(gid) * (1000.0 / _unitsPerEm), 2);

    private Fonts.MarkPlaces? _marks;
    internal override (double X, double Y)[]? PlacesOfMarks(int[] letterAndMarks)
    {
        if (!_tables.ContainsKey("GPOS")) return null;
        _marks ??= new(Lookups);
        int[] glyphs = Array.ConvertAll(letterAndMarks, GlyphFor);
        var places = _marks.Of(glyphs);
        if (letterAndMarks.Length == 2 && Fonts.MarkPlaces.HasNoCharacter(letterAndMarks[0], letterAndMarks[1]) && !_cff
            && _marks.Together(glyphs[0], glyphs[1]) is > 0 and var both && both < _numGlyphs && GlyphLocation(both) is (var data, > 10 and var length)
            && Fonts.MarkPlaces.SecondIn(_data.AsSpan(data, length), glyphs[0], glyphs[1]) is { } its) places = [places[0], its];
        return Array.ConvertAll(places, at => ((double)at.X / _unitsPerEm, (double)at.Y / _unitsPerEm));
    }

    internal override double WrittenAdvance(int codePoint) => codePoint < 32 ? 0 : WidthInFile(GlyphFor(codePoint)) / 1000;

    public override string FamilyName => _familyName;

    private (int Offset, int Length) GlyphLocation(int gid) => Program.GlyphLocation(gid);

    private FontProgram Program => _borrowed.Count == 0 ? new(_data, _tables, _numGlyphs, _longGlyphIndex)
        : new(_data, _tables, _numGlyphs, _longGlyphIndex, [.. _borrowed.Select(one => one.Glyph)], GlyphAdvanceUnits(_numGlyphs));

    /// <summary>A font program with these glyphs, the box all of them lie in, and how many stayed in the weight they are stored in though another is drawn.</summary>
    /// <param name="usedGlyphs">The glyphs.</param>
    /// <param name="cmap">A character map for the font program, or null for none.</param>
    /// <param name="second">Glyphs that are in it a second time: the number each has there, and the glyph. Null for none.</param>
    internal (byte[] Program, (int XMin, int YMin, int XMax, int YMax) Box, int Left) BuildSubset(IEnumerable<int> usedGlyphs, byte[]? cmap = null, IReadOnlyDictionary<int, int>? second = null)
    {
        var run = _weight is null ? null : new FontVariations.Run(_weight);
        byte[] program = Program.Subset(usedGlyphs, cmap, run, GlyphAdvanceUnits, out var box, second);
        return (program, box, run?.Left ?? 0);
    }

    /// <summary>
    /// Whether the font can be embedded so that people type in it. Not one with outlines in CFF, which has no such form here, nor one of symbols. Nor one that says that it
    /// may only be embedded to be read and printed, or not at all: a form that is filled in is a document that is edited. The font says it in its table OS/2 (fsType): nothing
    /// set there allows all, and of several the least strict counts.
    /// </summary>
    internal bool CanBeTypedIn => !_cff && !_symbol && _hasAscii && MayBeEdited;

    /// <summary>Whether the font allows that a document it is embedded in is edited: the last part of <see cref="CanBeTypedIn"/>.</summary>
    internal bool MayBeEdited => (!_tables.TryGetValue("OS/2", out var os2) || os2.Length < 10 || (U16(os2.Offset + 8) & 0xE) == 0 || (U16(os2.Offset + 8) & 8) != 0);

    /// <summary>
    /// The font as a simple one with every character of Windows-1252 it has, for the default appearance of form fields: a viewer draws in it what
    /// people type. It is not named as a subset, as viewers take another font for one that is.
    /// </summary>
    /// <param name="left">How many glyphs stayed in the weight they are stored in though another is drawn.</param>
    internal PdfDictionary ForTyping(out int left)
    {
        var glyphs = new SortedDictionary<int, int>(); // the glyph of each character
        var widths = new PdfArray();
        for (int code = 32; code < 256; code++)
        {
            int c = StandardFontFace.FromWinAnsi(code), gid = c < 0 ? 0 : GlyphFor(c);
            if (gid > 0) glyphs[c] = gid;
            widths.Add(new PdfNumber(gid > 0 ? WidthInFile(gid) : 0));
        }
        (byte[] program, var box, left) = BuildSubset(glyphs.Values, CharacterMapOf(glyphs));
        var file = PdfStream.Create(program);
        file.Dictionary.Set("Length1", (long)program.Length);
        var font = new PdfDictionary();
        font.Set("Type", "Font");
        font.Set("Subtype", "TrueType");
        font.Set("BaseFont", _psName);
        font.Set("Encoding", "WinAnsiEncoding");
        font.Set("FirstChar", 32L);
        font.Set("LastChar", 255L);
        font["Widths"] = widths;
        // Not symbolic (32): its codes are those of the encoding.
        font["FontDescriptor"] = new PdfRef(Descriptor(_psName, 32, "FontFile2", new PdfRef(file), box));
        return font;
    }

    /// <summary>What a PDF says of the font as a whole. <paramref name="flags"/> are those that are set beside the ones for a fixed width and for italics.</summary>
    private PdfDictionary Descriptor(string name, long flags, string key, PdfRef file, (int XMin, int YMin, int XMax, int YMax) box)
    {
        double k = 1000.0 / _unitsPerEm;
        var desc = new PdfDictionary();
        desc.Set("Type", "FontDescriptor");
        desc.Set("FontName", name);
        desc.Set("Flags", flags | (_fixedPitch ? 1L : 0) | (_italicAngle != 0 ? 64L : 0));
        desc["FontBBox"] = new PdfArray(box.XMin * k, box.YMin * k, box.XMax * k, box.YMax * k);
        desc.Set("ItalicAngle", _italicAngle);
        desc.Set("Ascent", _ascender * k);
        desc.Set("Descent", _descender * k);
        desc.Set("CapHeight", _capHeight * k);
        desc.Set("StemV", 80L);
        desc[key] = file;
        return desc;
    }

    /// <summary>A table cmap for Windows (3, 1) in format 4: a segment for each run of characters whose glyphs follow one another too.</summary>
    private static byte[] CharacterMapOf(SortedDictionary<int, int> glyphs)
    {
        var runs = new List<(int From, int To, int Glyph)>();
        foreach (var (c, glyph) in glyphs)
            if (runs.Count > 0 && runs[^1] is var last && last.To + 1 == c && last.Glyph + (c - last.From) == glyph) runs[^1] = last with { To = c };
            else runs.Add((c, c, glyph));
        // The last segment has to be this one, which leads to no glyph.
        runs.Add((0xFFFF, 0xFFFF, 0));
        int n = runs.Count, log = System.Numerics.BitOperations.Log2((uint)n), range = 2 << log;
        var map = new List<byte>(28 + 8 * n);
        // One table, for Windows and Unicode, that starts at byte 12; then its format, length and language, and what a search by halves goes by.
        Write(0, 1, 3, 1, 0, 12);
        Write(4, 16 + 8 * n, 0, 2 * n, range, log, 2 * n - range);
        foreach (var run in runs) Write(run.To);
        Write(0);
        foreach (var run in runs) Write(run.From);
        foreach (var run in runs) Write(run.From == 0xFFFF ? 1 : run.Glyph - run.From);
        foreach (var _ in runs) Write(0);
        return map.ToArray();

        void Write(params ReadOnlySpan<int> numbers)
        {
            foreach (int number in numbers) { map.Add((byte)(number >> 8)); map.Add((byte)number); }
        }
    }

    /// <summary>The tag of a subset: six uppercase letters derived from its codes, in their order.</summary>
    internal static string TagOf(IEnumerable<int> codes)
    {
        uint hash = 2166136261;
        foreach (int code in codes) hash = (hash ^ (uint)code) * 16777619;
        var tag = new char[6];
        for (int i = 0; i < 6; i++) { tag[i] = (char)('A' + hash % 26); hash /= 26; }
        return new string(tag);
    }

    /// <summary>The map from the codes to the text they stand for.</summary>
    internal static string BuildToUnicode(SortedDictionary<int, (int Glyph, string Text)> used)
    {
        var sb = new StringBuilder();
        sb.Append("/CIDInit /ProcSet findresource begin\n12 dict begin\nbegincmap\n");
        sb.Append("/CIDSystemInfo << /Registry (Adobe) /Ordering (UCS) /Supplement 0 >> def\n");
        sb.Append("/CMapName /Adobe-Identity-UCS def\n/CMapType 2 def\n");
        sb.Append("1 begincodespacerange\n<0000> <FFFF>\nendcodespacerange\n");
        var entries = used.Where(e => e.Key != 0).ToList();
        for (int i = 0; i < entries.Count; i += 100)
        {
            int n = Math.Min(100, entries.Count - i);
            sb.Append(n).Append(" beginbfchar\n");
            for (int j = i; j < i + n; j++)
            {
                sb.Append('<').Append(entries[j].Key.ToString("X4")).Append("> <");
                foreach (char c in entries[j].Value.Text) sb.Append(((int)c).ToString("X4"));
                sb.Append(">\n");
            }
            sb.Append("endbfchar\n");
        }
        sb.Append("endcmap\nCMapName currentdict /CMap defineresource pop\nend\nend\n");
        return sb.ToString();
    }

    internal override FontBinding Bind(PdfDocument doc) => new Binding(this);

    private sealed class Binding : FontBinding
    {
        private readonly TrueTypeFontFace _f;
        private SortedDictionary<int, (int Glyph, string Text)> _used = new(); // code -> the glyph and the text it stands for
        private readonly List<int> _given = new(); // the codes of _used in the order they were given

        public Binding(TrueTypeFontFace f) => _f = f;

        // How often glyphs were given or taken back, and what Version was when _objects was last made.
        private long _changes;
        private long _madeFor = -1;
        private Objects? _objects;

        public override long Version => _changes * 2 + (ForTyping ? 1 : 0);

        public override int Mark() => _given.Count;

        public override void Forget(int mark)
        {
            for (int i = mark; i < _given.Count; i++) _used.Remove(_given[i]);
            if (mark < _given.Count) _changes++;
            _given.RemoveRange(mark, _given.Count - mark);
        }

        private void Add(int code, int glyph, string text)
        {
            if (!_used.TryAdd(code, (glyph, text))) return;
            _given.Add(code);
            _changes++;
        }

        private SortedDictionary<int, (int Glyph, string Text)> Saved => ForTyping ? WithLetters(_f, _used) : _used;

        public override FontBinding ForMerged() => new Binding(_f);

        public override bool Fits(FontBinding other)
        {
            // Code 0 is the glyph for whatever the face lacks. The file does not say what it stands for.
            foreach (var (code, (_, text)) in ((Binding)other).Saved)
                if (code != 0 && _used.TryGetValue(code, out var here) && here.Text != text) return false;
            return true;
        }

        public override void Take(FontBinding other)
        {
            foreach (var (code, (glyph, text)) in ((Binding)other).Saved) Add(code, glyph, text);
        }

        /// <remarks>The two have one list of glyphs, so nothing is drawn with a copy and nothing is added to it.</remarks>
        public override void BecomeCopyOf(FontBinding other)
        {
            var from = (Binding)other;
            from.FinishWhenAsked();
            var objects = from._objects!;
            (_objects, _used) = (objects, objects.Used);
            ForTyping = from.ForTyping;
            _changes++;
            _madeFor = Version;
            Ref.IsMadeWhenAsked(objects.Copy);
        }

        // Until somebody asked for the objects nobody can have changed them.
        public override bool IsAsMade => Ref.AsRead is not { } asked || (_objects?.Print is { } print && PdfDocument.PrintOf(asked) == print);

        public override object Glyphs
        {
            get
            {
                FinishWhenAsked();
                return _objects!;
            }
        }

        public override int LeftAsStored
        {
            get
            {
                if (_f._weight is null || _used.Count == 0 && !ForTyping) return 0;
                FinishWhenAsked();
                return _objects!.Left;
            }
        }

        public override void Encode(LetterWithMarks.Glyph glyph, StringBuilder sb)
        {
            int code = _f.CodeOf(glyph.Number);
            if (!_used.TryGetValue(code, out var known)) Add(code, glyph.Number, glyph.Text);
            // As below, where it is the glyph of its character and not another form.
            else if (known.Text != glyph.Text && Rune.TryGetRuneAt(glyph.Text, 0, out var rune) && rune.Utf16SequenceLength == glyph.Text.Length
                && _f.GlyphFor(rune.Value) == glyph.Number && _f.SecondCodeOf(rune.Value) is >= 0 and var second) Add(code = second, glyph.Number, glyph.Text);
            sb.Append('<').Append(code.ToString("X4")).Append("> Tj");
        }

        public override void Encode(string text, StringBuilder sb, bool kerning)
        {
            // Kerned text needs a TJ array of strings and adjustments; plain text a single Tj string.
            var run = new StringBuilder();
            StringBuilder? array = null;
            int previous = -1;
            foreach (var rune in text.EnumerateRunes())
            {
                int cp = _f.Printable(rune.Value);
                if (cp < 0) continue;
                int gid = _f.GlyphFor(cp), code = _f.CodeOf(gid);
                // A glyph stands for the character it is drawn for: a space for a tab, "-" for a hyphen the face lacks.
                if (!_used.TryGetValue(code, out var known)) Add(code, gid, char.ConvertFromUtf32(cp));
                // It stands for another character already. Glyph 0, for what the face lacks, says nothing of the text.
                else if (gid != 0 && !IsText(known.Text, cp) && _f.SecondCodeOf(cp) is >= 0 and var second) Add(code = second, gid, char.ConvertFromUtf32(cp));
                // The setting of the face the text is drawn with. This binding serves both settings of the font.
                if (previous >= 0 && kerning)
                {
                    int kern = _f.KernUnits(previous, gid);
                    if (kern != 0)
                    {
                        array ??= new StringBuilder("[");
                        array.Append('<').Append(run).Append("> ").Append(PdfNumber.Format(-kern * 1000.0 / _f._unitsPerEm)).Append(' ');
                        run.Clear();
                    }
                }
                run.Append(code.ToString("X4"));
                previous = gid;
            }
            if (array is null) sb.Append('<').Append(run).Append("> Tj");
            else sb.Append(array).Append('<').Append(run).Append(">] TJ");
        }

        private static bool IsText(string text, int codePoint) =>
            codePoint < 0x10000 ? text.Length == 1 && text[0] == codePoint : text.Length == 2 && char.ConvertToUtf32(text[0], text[1]) == codePoint;

        // Nothing here can fail for a reason that lies in the font file: the constructor of the face has
        // checked every table that is read.
        public override void Finish()
        {
            _madeFor = -1;
            FinishWhenAsked();
        }

        public override void FinishWhenAsked()
        {
            if (_madeFor == Version) return;
            _madeFor = Version;
            if (_objects is null || _objects.Version != Version) _objects = new Objects(this);
            Ref.IsMadeWhenAsked(_objects.Copy);
        }

        /// <summary>
        /// The objects of the font with the glyphs it had at one time. They are made once, when they are first asked for,
        /// and each document that has the font gets a copy.
        /// </summary>
        private sealed class Objects
        {
            // Documents with one thread each can have the same objects, as they imported from the same source.
            private readonly Lazy<(PdfDictionary Font, ulong? Print, int Left)> _made;

            public Objects(Binding of)
            {
                var (face, forTyping, used) = (of._f, of.ForTyping, new SortedDictionary<int, (int Glyph, string Text)>(of._used));
                (Version, Used) = (of.Version, used);
                _made = new(() =>
                {
                    var font = Make(face, forTyping ? WithLetters(face, used) : used, out int left);
                    return (font, PdfDocument.PrintOf(font), left);
                });
            }

            public readonly long Version;
            public readonly SortedDictionary<int, (int Glyph, string Text)> Used;

            public ulong? Print => _made.Value.Print;
            public int Left => _made.Value.Left;

            public PdfObject Copy() => Of(_made.Value.Font);

            // The data of a stream is not copied: nobody can write to it.
            private static PdfObject Of(PdfObject o)
            {
                switch (o)
                {
                    case PdfRef r: return new PdfRef(Of(r.Value));
                    case PdfArray a: return new PdfArray(a.Items.Select(Of));
                    case PdfString t: return new PdfString((byte[])t.Bytes.Clone(), t.Hex);
                    case PdfStream s: return new PdfStream((PdfDictionary)Of(s.Dictionary), s.RawData);
                    case PdfDictionary d:
                        var copy = new PdfDictionary();
                        foreach (var (key, value) in d.Entries) copy[key] = Of(value);
                        return copy;
                    default: return o;
                }
            }
        }

        private static PdfDictionary Make(TrueTypeFontFace _f, SortedDictionary<int, (int Glyph, string Text)> used, out int left)
        {
            double k = 1000.0 / _f._unitsPerEm;
            string baseFont = TagOf(used.Keys) + "+" + _f._psName;

            PdfStream fontFile;
            var box = ((int)_f._xMin, (int)_f._yMin, (int)_f._xMax, (int)_f._yMax);
            left = 0;
            if (_f._cff)
            {
                // CFF outlines are embedded whole (no subsetting yet).
                baseFont = _f._psName;
                if (_f._charset is null)
                {
                    // In their OpenType wrapper.
                    fontFile = PdfStream.Create(_f._data);
                    fontFile.Dictionary.Set("Subtype", "OpenType");
                }
                else
                {
                    // Where the codes are CIDs, only the 'CFF ' table, byte for byte. In the wrapper the glyphs have
                    // numbers of their own besides, and viewers are known that go by those there, against the
                    // standard: they would show other characters. In a CFF font alone there is nothing but the CID to go by.
                    var (offset, length) = _f._tables["CFF "];
                    fontFile = PdfStream.Create(_f._data.AsSpan(offset, length).ToArray());
                    fontFile.Dictionary.Set("Subtype", "CIDFontType0C");
                }
            }
            else
            {
                (var subset, box, left) = _f.BuildSubset(used.Values.Select(one => one.Glyph),
                    second: used.Where(one => one.Key != one.Value.Glyph).ToDictionary(one => one.Key, one => one.Value.Glyph));
                fontFile = PdfStream.Create(subset);
                fontFile.Dictionary.Set("Length1", (long)subset.Length);
            }

            var desc = _f.Descriptor(baseFont, 4, _f._cff ? "FontFile3" : "FontFile2", new PdfRef(fontFile), box);

            var widths = new PdfArray();
            foreach (var (code, (glyph, _)) in used)
            {
                widths.Add(new PdfNumber((long)code));
                widths.Add(new PdfArray(_f.WidthInFile(glyph)));
            }
            var cid = new PdfDictionary();
            cid.Set("Type", "Font");
            cid.Set("Subtype", _f._cff ? "CIDFontType0" : "CIDFontType2");
            cid.Set("BaseFont", baseFont);
            // Codes that are CIDs keep the registry and ordering of codes that are glyph numbers. The encoding Identity-H goes with a
            // font of any character collection (ISO 32000-1, 9.7.5.2), and the viewer finds the glyph by the CID and
            // the charset of the embedded font alone. What each code means as text is in the map to Unicode, so nothing
            // is left for the name of a collection to say.
            var sys = new PdfDictionary();
            sys["Registry"] = new PdfString(Encoding.ASCII.GetBytes("Adobe"));
            sys["Ordering"] = new PdfString(Encoding.ASCII.GetBytes("Identity"));
            sys.Set("Supplement", 0L);
            cid["CIDSystemInfo"] = sys;
            cid["FontDescriptor"] = new PdfRef(desc);
            cid.Set("DW", 1000L);
            cid["W"] = widths;
            if (!_f._cff) cid.Set("CIDToGIDMap", "Identity");

            var font = new PdfDictionary();
            font.Set("Type", "Font");
            font.Set("Subtype", "Type0");
            font.Set("BaseFont", baseFont);
            font.Set("Encoding", "Identity-H");
            font["DescendantFonts"] = new PdfArray(new PdfObject[] { new PdfRef(cid) });
            font["ToUnicode"] = new PdfRef(PdfStream.Create(Encoding.ASCII.GetBytes(BuildToUnicode(used))));
            return font;
        }

        /// <summary>What was drawn, and the letters, digits and signs of the European languages that the face has.</summary>
        private static SortedDictionary<int, (int Glyph, string Text)> WithLetters(TrueTypeFontFace _f, SortedDictionary<int, (int Glyph, string Text)> _used)
        {
            var all = new SortedDictionary<int, (int Glyph, string Text)>(_used);
            // Latin with its extensions for Europe and Turkey, Romanian, Greek, Cyrillic, the capital sharp s, dashes, quotes, euro.
            foreach (var (first, last) in ((int, int)[])[(0x20, 0x7E), (0xA0, 0x17F), (0x218, 0x21B), (0x384, 0x3CE), (0x400, 0x45F), (0x490, 0x491), (0x1E9E, 0x1E9E), (0x2010, 0x2026), (0x2030, 0x2030), (0x2039, 0x203A), (0x20AC, 0x20AC), (0x2116, 0x2116), (0x2122, 0x2122)])
                for (int c = first; c <= last; c++)
                    if (_f.Printable(c) == c && _f.GlyphFor(c) is > 0 and int gid) all.TryAdd(_f.CodeOf(gid), (gid, char.ConvertFromUtf32(c)));
            return all;
        }
    }
}
